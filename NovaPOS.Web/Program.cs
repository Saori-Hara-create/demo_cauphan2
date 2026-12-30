using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using COP.Container;
using COP.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Nạp động trực tiếp kho 8 tệp nhị phân .dll hộp đen (0% mã nguồn Project 1)
string projectRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, ".."));
string pluginDir = Path.Combine(projectRoot, "plugins");
ComponentContainer posContainer = new(pluginDir);
posContainer.DiscoverAndVerifyAssemblies();

var catalog = new List<NovaProduct>
{
    new("LAP-THINK", "Laptop ThinkPad X1 Carbon", 28500000m, 1.15, "Máy tính", "Core Ultra 7 · 32GB · 1TB", 14),
    new("LAP-MAC14", "MacBook Pro 14 M4 Pro", 46900000m, 1.55, "Máy tính", "M4 Pro · 24GB · 512GB", 8),
    new("MON-27Q", "Màn hình 27\" 2K IPS 100Hz", 5400000m, 4.80, "Hiển thị", "QHD 2560×1440 · 99% sRGB", 22),
    new("MON-34UW", "Màn hình Cong 34\" UltraWide", 8900000m, 6.40, "Hiển thị", "UWQHD 144Hz · USB-C 65W", 9),
    new("RAM-32G", "Kit RAM DDR5 32GB 5600MHz", 2650000m, 0.25, "Linh kiện", "Dual-Channel 2×16GB · CL36", 35),
    new("SSD-1TB", "Ổ cứng NVMe Gen4 1TB", 1850000m, 0.40, "Lưu trữ", "Đọc 7400MB/s · Tản nhiệt nhôm", 40),
    new("SSD-2TB", "Ổ cứng Di động SSD 2TB", 3450000m, 0.30, "Lưu trữ", "USB 3.2 Gen2x2 · Chống sốc IP65", 19),
    new("KB-MECH", "Bàn phím cơ không dây 75%", 1150000m, 1.20, "Phụ kiện", "Hot-Swap · 3 Mode · Pin 4000mAh", 28),
    new("MOU-PRO", "Chuột Ergonomic Pro 8K", 890000m, 0.20, "Phụ kiện", "Siêu nhẹ 58g · USB-C / 2.4GHz", 46)
};

string posDataDir = Path.Combine(projectRoot, "data");
Directory.CreateDirectory(posDataDir);
string posDbPath = Path.Combine(posDataDir, "novapos_store.db");
string posConnStr = $"Data Source={posDbPath}";
var shiftOrders = new List<ShiftReceiptRecord>();
object syncLock = new();

void InitPosDb()
{
    using SqliteConnection conn = new(posConnStr);
    conn.Open();
    using SqliteCommand cmd = conn.CreateCommand();
    cmd.CommandText = """
        CREATE TABLE IF NOT EXISTS ShiftReceipts (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            OrderCode TEXT NOT NULL,
            Timestamp TEXT NOT NULL,
            CustomerName TEXT NOT NULL,
            Tier TEXT NOT NULL,
            Province TEXT NOT NULL,
            Subtotal REAL NOT NULL,
            DiscountAmount REAL NOT NULL,
            TaxAmount REAL NOT NULL,
            ShippingFee REAL NOT NULL,
            GrandTotal REAL NOT NULL,
            PaymentChannel TEXT NOT NULL,
            TransactionId TEXT NOT NULL,
            AuditId TEXT NOT NULL,
            PricingId TEXT NOT NULL,
            ShippingId TEXT NOT NULL,
            PaymentId TEXT NOT NULL,
            Status TEXT NOT NULL,
            ItemsJson TEXT NOT NULL
        );
        """;
    cmd.ExecuteNonQuery();

    using SqliteCommand sel = conn.CreateCommand();
    sel.CommandText = """
        SELECT OrderCode, Timestamp, CustomerName, Tier, Province,
               Subtotal, DiscountAmount, TaxAmount, ShippingFee, GrandTotal,
               PaymentChannel, TransactionId, AuditId, PricingId, ShippingId, PaymentId, Status, ItemsJson
        FROM ShiftReceipts
        ORDER BY Id DESC
        LIMIT 100;
        """;
    using SqliteDataReader r = sel.ExecuteReader();
    while (r.Read())
    {
        var items = JsonSerializer.Deserialize<List<OrderLineItem>>(r.GetString(17)) ?? new List<OrderLineItem>();
        shiftOrders.Add(new ShiftReceiptRecord(
            r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
            (decimal)r.GetDouble(5), (decimal)r.GetDouble(6), (decimal)r.GetDouble(7), (decimal)r.GetDouble(8), (decimal)r.GetDouble(9),
            r.GetString(10), r.GetString(11), r.GetString(12), r.GetString(13), r.GetString(14), r.GetString(15), r.GetString(16), items
        ));
    }
}

void SaveShiftReceipt(ShiftReceiptRecord rec)
{
    using SqliteConnection conn = new(posConnStr);
    conn.Open();
    using SqliteCommand cmd = conn.CreateCommand();
    cmd.CommandText = """
        INSERT INTO ShiftReceipts (
            OrderCode, Timestamp, CustomerName, Tier, Province,
            Subtotal, DiscountAmount, TaxAmount, ShippingFee, GrandTotal,
            PaymentChannel, TransactionId, AuditId, PricingId, ShippingId, PaymentId, Status, ItemsJson
        ) VALUES (
            $oc, $ts, $cn, $tier, $prov,
            $sub, $disc, $tax, $ship, $grand,
            $ch, $tx, $aud, $pId, $sId, $payId, $st, $items
        );
        """;
    cmd.Parameters.AddWithValue("$oc", rec.OrderCode);
    cmd.Parameters.AddWithValue("$ts", rec.Timestamp);
    cmd.Parameters.AddWithValue("$cn", rec.CustomerName);
    cmd.Parameters.AddWithValue("$tier", rec.Tier);
    cmd.Parameters.AddWithValue("$prov", rec.Province);
    cmd.Parameters.AddWithValue("$sub", (double)rec.Subtotal);
    cmd.Parameters.AddWithValue("$disc", (double)rec.DiscountAmount);
    cmd.Parameters.AddWithValue("$tax", (double)rec.TaxAmount);
    cmd.Parameters.AddWithValue("$ship", (double)rec.ShippingFee);
    cmd.Parameters.AddWithValue("$grand", (double)rec.GrandTotal);
    cmd.Parameters.AddWithValue("$ch", rec.PaymentChannel);
    cmd.Parameters.AddWithValue("$tx", rec.TransactionId);
    cmd.Parameters.AddWithValue("$aud", rec.AuditId);
    cmd.Parameters.AddWithValue("$pId", rec.PricingId);
    cmd.Parameters.AddWithValue("$sId", rec.ShippingId);
    cmd.Parameters.AddWithValue("$payId", rec.PaymentId);
    cmd.Parameters.AddWithValue("$st", rec.Status);
    cmd.Parameters.AddWithValue("$items", JsonSerializer.Serialize(rec.Items));
    cmd.ExecuteNonQuery();
}

InitPosDb();

WebApplication app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/pos/info", () =>
{
    var comps = posContainer.GetAllComponents();
    return Results.Ok(new
    {
        appName = "NovaPOS Retail Suite (Standalone Project 2)",
        port = 5299,
        reusedPluginDirectory = posContainer.PluginDirectory,
        reusedAssembliesCount = comps.Count,
        binaryOnlyReuse = true,
        catalog,
        components = comps,
        activeBindings = posContainer.GetActiveSlotBindings()
    });
});

app.MapPost("/api/pos/quote-compare", (NovaCheckoutRequest dto) =>
{
    if (dto.Items is null || dto.Items.Count == 0)
        return Results.BadRequest(new { error = "Giỏ hàng POS đang trống." });

    lock (syncLock)
    {
        var req = new OrderRequest(
            OrderCode: string.IsNullOrWhiteSpace(dto.OrderCode) ? $"NPOS-{DateTime.Now:HHmmss}" : dto.OrderCode,
            CustomerName: string.IsNullOrWhiteSpace(dto.CustomerName) ? "Khách lẻ tại quầy" : dto.CustomerName,
            Tier: dto.Tier,
            Province: string.IsNullOrWhiteSpace(dto.Province) ? "Thái Nguyên" : dto.Province,
            VoucherCode: dto.VoucherCode ?? string.Empty,
            SimulateFault: false,
            Items: dto.Items
        );

        posContainer.ActivateComponent(string.IsNullOrWhiteSpace(dto.ShippingComponentId) ? "comp.shipping.ghn-adapter" : dto.ShippingComponentId);
        posContainer.ActivateComponent(string.IsNullOrWhiteSpace(dto.PaymentComponentId) ? "comp.payment.vietqr" : dto.PaymentComponentId);

        posContainer.ActivateComponent("comp.pricing.standard");
        OrderPipelineExecutionResult stdRes = posContainer.ExecuteOrderPipeline(req);

        posContainer.ActivateComponent("comp.pricing.tiered-vip");
        OrderPipelineExecutionResult vipRes = posContainer.ExecuteOrderPipeline(req);

        if (!string.IsNullOrWhiteSpace(dto.PricingComponentId))
            posContainer.ActivateComponent(dto.PricingComponentId);

        decimal savings = (stdRes.Success && vipRes.Success) ? stdRes.GrandTotal - vipRes.GrandTotal : 0m;
        return Results.Ok(new
        {
            orderCode = req.OrderCode,
            standardQuote = stdRes,
            vipQuote = vipRes,
            savingsWithVip = savings
        });
    }
});

app.MapPost("/api/pos/checkout", (NovaCheckoutRequest dto) =>
{
    lock (syncLock)
    {
        string pricingId = string.IsNullOrWhiteSpace(dto.PricingComponentId) ? "comp.pricing.tiered-vip" : dto.PricingComponentId;
        string shippingId = string.IsNullOrWhiteSpace(dto.ShippingComponentId) ? "comp.shipping.ghn-adapter" : dto.ShippingComponentId;
        string paymentId = string.IsNullOrWhiteSpace(dto.PaymentComponentId) ? "comp.payment.vietqr" : dto.PaymentComponentId;

        posContainer.ActivateComponent(pricingId);
        posContainer.ActivateComponent(shippingId);
        posContainer.ActivateComponent(paymentId);

        var req = new OrderRequest(
            OrderCode: string.IsNullOrWhiteSpace(dto.OrderCode) ? $"NPOS-{DateTime.Now:HHmmss}" : dto.OrderCode,
            CustomerName: string.IsNullOrWhiteSpace(dto.CustomerName) ? "Khách lẻ tại quầy" : dto.CustomerName,
            Tier: dto.Tier,
            Province: string.IsNullOrWhiteSpace(dto.Province) ? "Thái Nguyên" : dto.Province,
            VoucherCode: dto.VoucherCode ?? string.Empty,
            SimulateFault: dto.SimulateFault,
            Items: dto.Items ?? new List<OrderLineItem>()
        );

        OrderPipelineExecutionResult result = posContainer.ExecuteOrderPipeline(req);
        string ts = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");

        if (result.Success)
        {
            var receipt = new ShiftReceiptRecord(
                req.OrderCode,
                ts,
                req.CustomerName,
                req.Tier.ToString(),
                req.Province,
                result.Pricing?.Subtotal ?? 0m,
                result.Pricing?.DiscountAmount ?? 0m,
                result.Pricing?.TaxAmount ?? 0m,
                result.Shipping?.ShippingFee ?? 0m,
                result.GrandTotal,
                result.Payment?.ChannelName ?? "",
                result.Payment?.TransactionId ?? "",
                result.Audit?.AuditId ?? "",
                pricingId,
                shippingId,
                paymentId,
                "HOAN_TAT",
                req.Items.ToList()
            );
            shiftOrders.Insert(0, receipt);
            SaveShiftReceipt(receipt);
        }

        return Results.Ok(new
        {
            receiptTimestamp = ts,
            activeBindings = posContainer.GetActiveSlotBindings(),
            execution = result
        });
    }
});

// Báo giá sỉ hàng loạt cho nhiều đại lý (tái sử dụng ma trận 2 Pricing .dll x 2 Shipping .dll)
app.MapPost("/api/pos/bulk-quote", (List<NovaCheckoutRequest> batch) =>
{
    var rows = new List<object>();
    lock (syncLock)
    {
        foreach (var dto in batch)
        {
            var req = new OrderRequest(
                dto.OrderCode ?? $"B2B-{DateTime.Now:HHmmss}",
                dto.CustomerName ?? "Đại lý",
                dto.Tier,
                dto.Province ?? "Thái Nguyên",
                dto.VoucherCode ?? "COP10",
                false,
                dto.Items ?? new List<OrderLineItem>()
            );

            posContainer.ActivateComponent("comp.payment.vietqr");
            posContainer.ActivateComponent("comp.shipping.ghn-adapter");
            posContainer.ActivateComponent("comp.pricing.standard");
            var stdGhn = posContainer.ExecuteOrderPipeline(req);

            posContainer.ActivateComponent("comp.pricing.tiered-vip");
            var vipGhn = posContainer.ExecuteOrderPipeline(req);

            posContainer.ActivateComponent("comp.shipping.internal");
            var vipInt = posContainer.ExecuteOrderPipeline(req);

            decimal bestTotal = Math.Min(vipGhn.GrandTotal, vipInt.GrandTotal);
            string bestCarrier = vipGhn.GrandTotal <= vipInt.GrandTotal ? "GhnAdapter.dll" : "InternalExpress.dll";
            rows.Add(new
            {
                orderCode = req.OrderCode,
                customerName = req.CustomerName,
                tier = req.Tier.ToString(),
                province = req.Province,
                subtotal = vipGhn.Pricing?.Subtotal ?? 0m,
                standardTotal = stdGhn.GrandTotal,
                vipGhnTotal = vipGhn.GrandTotal,
                vipInternalTotal = vipInt.GrandTotal,
                bestTotal,
                bestCarrier,
                savings = stdGhn.GrandTotal - bestTotal
            });
        }
    }
    return Results.Ok(new { processedCount = rows.Count, results = rows });
});

app.MapGet("/api/pos/history", () => Results.Ok(new
{
    totalOrders = shiftOrders.Count,
    totalRevenue = shiftOrders.Where(o => o.Status == "HOAN_TAT").Sum(o => o.GrandTotal),
    totalVat = shiftOrders.Where(o => o.Status == "HOAN_TAT").Sum(o => o.TaxAmount),
    totalDiscount = shiftOrders.Where(o => o.Status == "HOAN_TAT").Sum(o => o.DiscountAmount),
    orders = shiftOrders,
    auditLogs = posContainer.GetAuditLogs()
}));

app.Run("http://localhost:5299");

public sealed record NovaProduct(string Sku, string Name, decimal UnitPrice, double WeightKg, string Category, string Specs, int Stock);

public sealed record NovaCheckoutRequest(
    string? OrderCode,
    string? CustomerName,
    CustomerTier Tier,
    string? Province,
    string? VoucherCode,
    string? PricingComponentId,
    string? ShippingComponentId,
    string? PaymentComponentId,
    List<OrderLineItem> Items,
    bool SimulateFault = false
);

public sealed record ShiftReceiptRecord(
    string OrderCode,
    string Timestamp,
    string CustomerName,
    string Tier,
    string Province,
    decimal Subtotal,
    decimal DiscountAmount,
    decimal TaxAmount,
    decimal ShippingFee,
    decimal GrandTotal,
    string PaymentChannel,
    string TransactionId,
    string AuditId,
    string PricingId,
    string ShippingId,
    string PaymentId,
    string Status,
    List<OrderLineItem> Items
);
