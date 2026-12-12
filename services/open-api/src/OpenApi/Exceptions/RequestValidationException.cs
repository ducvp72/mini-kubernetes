namespace MiniK8s.OpenApi.Exceptions;

public sealed class RequestValidationException : Exception
{
    public RequestValidationException(string message, IReadOnlyDictionary<string, string[]> errors)
        : base(message)
    {
        ArgumentNullException.ThrowIfNull(errors);
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
