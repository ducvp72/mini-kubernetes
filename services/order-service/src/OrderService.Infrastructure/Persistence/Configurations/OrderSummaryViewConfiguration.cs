using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderService.Domain.Entities;

namespace OrderService.Infrastructure.Persistence.Configurations;

public sealed class OrderSummaryViewConfiguration : IEntityTypeConfiguration<OrderSummaryView>
{
    public void Configure(EntityTypeBuilder<OrderSummaryView> builder)
    {
        builder.ToView("vw_order_summary");
        builder.HasNoKey();

        builder.Property(x => x.Id).HasColumnName("id").HasConversion<long>();
        builder.Property(x => x.OrderCode).HasColumnName("order_code");
        builder.Property(x => x.CustomerId).HasColumnName("customer_id");
        builder.Property(x => x.Sku).HasColumnName("sku");
        builder.Property(x => x.Quantity).HasColumnName("quantity").HasConversion<int>();
        builder.Property(x => x.UnitPrice).HasColumnName("unit_price").HasColumnType("decimal(18,2)");
        builder.Property(x => x.TotalAmount).HasColumnName("total_amount").HasColumnType("decimal(18,2)");
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<byte>();
        builder.Property(x => x.CallbackUrl).HasColumnName("callback_url");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Property(x => x.InvoiceBlobName).HasColumnName("invoice_blob_name");
        builder.Property(x => x.InvoiceVersion).HasColumnName("invoice_version");
        builder.Property(x => x.InvoiceGeneratedAt).HasColumnName("invoice_generated_at");
    }
}
