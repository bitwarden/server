namespace Bit.Core.Exceptions;

/// <summary>
/// Rejects a request that was parsed but is invalid, and that the client can correct. Results in 422.
/// </summary>
public class UnprocessableEntityException : Exception
{
    public UnprocessableEntityException(string message) : base(message) { }
}
