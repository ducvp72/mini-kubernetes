using System.Text;
using NUnit.Framework;
using OrderService.Application.Abstractions;
using OrderService.Domain.Enums;
using OrderService.Infrastructure.Storage;

namespace OrderService.Tests.Unit.Infrastructure;

[TestFixture]
[Category("Unit")]
public sealed class SimpleInvoicePdfGeneratorTests
{
    [Test]
    public void Generate_ProducesDeterministicValidPdfWithOrderFields()
    {
        var generator = new SimpleInvoicePdfGenerator();
        var data = new InvoiceDocumentData(
            "01936a1b-7c4d-7000-8000-000000000001",
            "cust-1001",
            "SKU-(FLASH)\\01",
            3,
            19.99m,
            59.97m,
            OrderStatus.Confirmed,
            2,
            new DateTime(2026, 12, 12, 10, 30, 45, 123, DateTimeKind.Utc));

        var bytes1 = generator.Generate(data);
        var bytes2 = generator.Generate(data);

        Assert.That(bytes1, Is.EqualTo(bytes2));

        var pdfText = Encoding.Latin1.GetString(bytes1);
        Assert.Multiple(() =>
        {
            Assert.That(pdfText, Does.StartWith("%PDF-1.4\n"));
            Assert.That(pdfText, Does.EndWith("%%EOF\n"));
            Assert.That(pdfText, Does.Contain("xref\n0 6\n"));
            Assert.That(pdfText, Does.Contain("MINI-KUBERNETES ORDER INVOICE"));
            Assert.That(pdfText, Does.Contain("Order Code: 01936a1b-7c4d-7000-8000-000000000001"));
            Assert.That(pdfText, Does.Contain("Customer ID: cust-1001"));
            Assert.That(pdfText, Does.Contain(@"SKU: SKU-\(FLASH\)\\01"));
            Assert.That(pdfText, Does.Contain("Quantity: 3"));
            Assert.That(pdfText, Does.Contain("Unit Price: 19.99"));
            Assert.That(pdfText, Does.Contain("Total Amount: 59.97"));
            Assert.That(pdfText, Does.Contain("Status: CONFIRMED"));
            Assert.That(pdfText, Does.Contain("Invoice Version: v2"));
            Assert.That(pdfText, Does.Contain(@"Generated At \(UTC\): 2026-12-12T10:30:45.123000Z"));
        });
    }

    [Test]
    public void Generate_NullData_ThrowsArgumentNullException()
    {
        var generator = new SimpleInvoicePdfGenerator();
        Assert.Throws<ArgumentNullException>(() => generator.Generate(null!));
    }
}
