using Bit.Core.AdminConsole.Utilities.v2;

namespace Bit.Api.AdminConsole.Authorization.Groups;

/// <summary>
/// The caller cannot save the group or one of its collections. Returns a 404 so it does not reveal what exists.
/// </summary>
public record GroupSaveNotAuthorized : NotFoundError;

public record CannotAddSelfToGroup() : BadRequestError("You cannot add yourself to groups.");
