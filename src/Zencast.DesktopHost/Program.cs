using Zencast.Core;
using Zencast.Core.Logging;
using Zencast.DesktopHost;

var options = new CastOptions
{
    FriendlyName = "Zencast Mac",
    HttpPort = 8088
};
var playerMode = DesktopPlayerMode.None;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--name" when i + 1 < args.Length:
            options.FriendlyName = args[++i];
            break;
        case "--port" when i + 1 < args.Length && int.TryParse(args[++i], out var port):
            options.HttpPort = port;
            break;
        case "--ip" when i + 1 < args.Length:
            options.AdvertiseIp = args[++i];
            break;
        case "--player" when i + 1 < args.Length:
            playerMode = args[++i].ToLowerInvariant() switch
            {
                "mpv" => DesktopPlayerMode.Mpv,
                "vlc" => DesktopPlayerMode.Vlc,
                "iina" => DesktopPlayerMode.Iina,
                _ => DesktopPlayerMode.None
            };
            break;
    }
}

var logs = new CastLogStore();
using var player = new DesktopPlayerBackend(playerMode, logs);
await using var receiver = new ZencastReceiver(options, player, logs);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

await receiver.StartAsync(cts.Token);

Console.WriteLine("=================================================");
Console.WriteLine($" Zencast DesktopHost 已启动");
Console.WriteLine($" 设备名称 : {options.FriendlyName}");
Console.WriteLine($" 广播 IP  : {receiver.ResolvedIp}");
Console.WriteLine($" SSDP 状态: {(receiver.SsdpActive ? "已监听 UDP 1900" : "未绑定 UDP 1900 (可用 /cast 测试)")}");
Console.WriteLine($" 播放模式 : {playerMode}");
Console.WriteLine($" 实时日志 : {receiver.LogsUrl}");
Console.WriteLine($" 手动推链 : {receiver.CastPageUrl}");
Console.WriteLine(" 按 Ctrl+C 退出");
Console.WriteLine("=================================================");

try
{
    await Task.Delay(Timeout.Infinite, cts.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("\n正在发送 ssdp:byebye 并停止 Zencast...");
}
