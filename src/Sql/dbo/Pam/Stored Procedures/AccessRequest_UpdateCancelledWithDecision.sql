CREATE PROCEDURE [dbo].[AccessRequest_UpdateCancelledWithDecision]
    @AccessRequestId UNIQUEIDENTIFIER,
    @AccessDecisionId UNIQUEIDENTIFIER,
    @ApproverId UNIQUEIDENTIFIER,
    @Verdict TINYINT,
    @Comment NVARCHAR(MAX) = NULL,
    @Now DATETIME2(7)
AS
BEGIN
    SET NOCOUNT ON
    -- XACT_ABORT rolls back errors that skip CATCH (batch-aborting errors, client timeouts).
    SET XACT_ABORT ON

    BEGIN TRY
        -- Approver retraction of a not-yet-activated request; AccessDecision is inserted only on an actual transition.
        BEGIN TRANSACTION

        -- Claims the row first, like [AccessRequest_UpdateCancelled], to serialize against a concurrent activation.
        DECLARE @Claimed TINYINT
        SELECT @Claimed = [Action]
        FROM [dbo].[AccessRequest] WITH (UPDLOCK, ROWLOCK)
        WHERE [Id] = @AccessRequestId

        UPDATE [dbo].[AccessRequest]
        SET [Action] = 2, -- Denied
            [ActionDate] = @Now
        WHERE [Id] = @AccessRequestId
            AND [Action] IN (0, 1) -- None (open) or Approved
            AND [NotAfter] > @Now
            AND NOT EXISTS (SELECT 1 FROM [dbo].[AccessLease] L WHERE L.[AccessRequestId] = @AccessRequestId)
            AND [ExtensionOfLeaseId] IS NULL

        DECLARE @Rows INT = @@ROWCOUNT

        IF @Rows > 0
        BEGIN
            INSERT INTO [dbo].[AccessDecision]
            (
                [Id], [AccessRequestId], [DeciderKind], [ApproverId], [ConditionKind],
                [Verdict], [Comment], [EvaluationContext], [CreationDate]
            )
            VALUES
            (
                @AccessDecisionId, @AccessRequestId, 1 /* Human */, @ApproverId, NULL,
                @Verdict, @Comment, NULL, @Now
            )
        END

        COMMIT TRANSACTION

        -- 1 when this call retracted the request, 0 when it was no longer retractable.
        SELECT CAST(CASE WHEN @Rows > 0 THEN 1 ELSE 0 END AS BIT)
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
