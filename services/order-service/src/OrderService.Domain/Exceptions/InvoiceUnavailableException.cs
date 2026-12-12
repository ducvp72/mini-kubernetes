namespace OrderService.Domain.Exceptions;

public sealed class InvoiceUnavailableException : Exception
{
    public InvoiceUnavailableException(string message)
        : base(message)
    {
    }
}
