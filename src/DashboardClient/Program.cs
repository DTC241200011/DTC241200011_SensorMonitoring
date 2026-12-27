using Microsoft.AspNetCore.SignalR.Client;
using Shared.Contracts;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// Địa chỉ hub lấy từ biến môi trường (dùng khi chạy trong Docker), mặc định là chạy trên máy
var hubUrl = Environment.GetEnvironmentVariable("Notification__HubUrl")
             ?? "http://localhost:5100/hubs/alerts";

void Print(ConsoleColor color, string text)
{
    Console.ForegroundColor = color;
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {text}");
    Console.ResetColor();
}

var connection = new HubConnectionBuilder()
    .WithUrl(hubUrl)
    .WithAutomaticReconnect(new ForeverRetryPolicy())
    .Build();

// Nhận cảnh báo realtime từ Notification Service
connection.On<ThresholdExceeded>("ThresholdExceeded", alert =>
    Print(ConsoleColor.Red,
        $"CANH BAO: {alert.SensorName} = {alert.Value} (nguong {alert.Threshold}), " +
        $"do luc {alert.Timestamp.ToLocalTime():HH:mm:ss}"));

connection.Reconnecting += _ =>
{
    Print(ConsoleColor.Yellow, "Mat ket noi, dang ket noi lai...");
    return Task.CompletedTask;
};
connection.Reconnected += _ =>
{
    Print(ConsoleColor.Green, "Da ket noi lai");
    return Task.CompletedTask;
};

// Lần kết nối đầu tiên: thử lại cho đến khi Notification Service sẵn sàng
while (true)
{
    try
    {
        await connection.StartAsync();
        Print(ConsoleColor.Green, $"Da ket noi toi {hubUrl}");
        break;
    }
    catch (Exception ex)
    {
        Print(ConsoleColor.Yellow, $"Chua ket noi duoc ({ex.Message}), thu lai sau 5 giay");
        await Task.Delay(TimeSpan.FromSeconds(5));
    }
}

Print(ConsoleColor.Cyan, "Dang cho canh bao... Nhan Ctrl+C de thoat.");
await Task.Delay(Timeout.Infinite);

// Thử kết nối lại mãi mãi, mỗi 5 giây
class ForeverRetryPolicy : IRetryPolicy
{
    public TimeSpan? NextRetryDelay(RetryContext retryContext) => TimeSpan.FromSeconds(5);
}