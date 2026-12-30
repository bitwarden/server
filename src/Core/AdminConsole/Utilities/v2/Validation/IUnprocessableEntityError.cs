namespace Bit.Core.AdminConsole.Utilities.v2.Validation;

/// <summary>
/// Marks an error as an invalid request that the client can correct. The API layer uses this to choose the
/// response status, so Core errors stay free of HTTP concerns.
/// </summary>
public interface IUnprocessableEntityError;
