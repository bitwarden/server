using Bit.Core.AdminConsole.Utilities.v2;

namespace Bit.Api.AdminConsole.Authorization.Groups;

/// <summary>
/// The caller cannot save the group, or cannot change access to one of the posted collections. It is a not found error,
/// so that the response does not reveal which resources exist.
/// </summary>
public record GroupSaveNotAuthorized : NotFoundError;

public record CannotAddSelfToGroup() : BadRequestError("You cannot add yourself to groups.");
