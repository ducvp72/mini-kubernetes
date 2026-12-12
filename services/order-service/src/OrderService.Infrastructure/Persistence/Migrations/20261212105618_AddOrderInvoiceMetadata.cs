using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderInvoiceMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "invoice_blob_name",
                table: "orders",
                type: "varchar(512)",
                unicode: false,
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "invoice_generated_at",
                table: "orders",
                type: "datetime2(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "invoice_version",
                table: "orders",
                type: "int",
                nullable: false,
                defaultValueSql: "0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_orders_invoice_version",
                table: "orders",
                sql: "invoice_version >= 0");

            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW dbo.vw_order_summary AS
                SELECT
                    id,
                    order_code,
                    customer_id,
                    sku,
                    quantity,
                    unit_price,
                    CAST(quantity * unit_price AS DECIMAL(18,2)) AS total_amount,
                    status,
                    callback_url,
                    created_at,
                    updated_at,
                    invoice_blob_name,
                    invoice_version,
                    invoice_generated_at
                FROM dbo.orders;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR ALTER VIEW dbo.vw_order_summary AS
                SELECT
                    id,
                    order_code,
                    customer_id,
                    sku,
                    quantity,
                    unit_price,
                    CAST(quantity * unit_price AS DECIMAL(18,2)) AS total_amount,
                    status,
                    created_at
                FROM dbo.orders;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_orders_invoice_version",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "invoice_blob_name",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "invoice_generated_at",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "invoice_version",
                table: "orders");
        }
    }
}
