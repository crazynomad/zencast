using Zencast.Core;
using Zencast.Core.Localization;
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
        case "--lang" when i + 1 < args.Length:
            options.Language = LanguageHelper.NormalizePreference(args[++i]);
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

var activeLang = LanguageHelper.Resolve(options.Language);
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
if (activeLang == AppLanguage.ZhCn)
{
    Console.WriteLine(" Zencast DesktopHost 已启动");
    Console.WriteLine($" 设备名称 : {options.FriendlyName}");
    Console.WriteLine($" 界面语言 : {options.Language} (当前: {LanguageHelper.ToCode(activeLang)})");
    Console.WriteLine($" 广播 IP  : {receiver.ResolvedIp}");
    Console.WriteLine($" SSDP 状态: {(receiver.SsdpActive ? "已监听 UDP 1900" : "未绑定 UDP 1900 (可用 /cast 测试)")}");
    Console.WriteLine($" 播放模式 : {playerMode}");
    Console.WriteLine($" 实时日志 : {receiver.LogsUrl}");
    Console.WriteLine($" 手动推链 : {receiver.CastPageUrl}");
    Console.WriteLine(" 按 Ctrl+C 退出");
}
else
{
    Console.WriteLine(" Zencast DesktopHost started");
    Console.WriteLine($" Device Name : {options.FriendlyName}");
    Console.WriteLine($" Language    : {options.Language} (active: {LanguageHelper.ToCode(activeLang)})");
    Console.WriteLine($" Advertise IP: {receiver.ResolvedIp}");
    Console.WriteLine($" SSDP Status : {(receiver.SsdpActive ? "Listening on UDP 1900" : "UDP 1900 unavailable (use /cast to test)")}");
    Console.WriteLine($" Player Mode : {playerMode}");
    Console.WriteLine($" Live Logs   : {receiver.LogsUrl}");
    Console.WriteLine($" Web Console : {receiver.CastPageUrl}");
    Console.WriteLine(" Press Ctrl+C to exit");
}
Console.WriteLine("=================================================");

try
{
    await Task.Delay(Timeout.Infinite, cts.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine(activeLang == AppLanguage.ZhCn
        ? "\n正在发送 ssdp:byebye 并停止 Zencast..."
        : "\nSending ssdp:byebye and stopping Zencast...");
}
