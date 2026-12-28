using RAC.Infrastructure;
using System.Text;

if (args.Length == 2 && args[0] == "collect" && OperatingSystem.IsWindows())
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    try
    {
        var source = new RacWindowsHostResourceSource(args[1],TimeSpan.FromMilliseconds(250));
        var reading = await source.ReadAsync(deadline.Token);
        await Console.OpenStandardOutput().WriteAsync(RacHostTelemetryDocument.Encode(reading),deadline.Token);
        return 0;
    }
    catch (Exception ex) when (ex is ArgumentException or IOException or OperationCanceledException)
    {
        Console.Error.WriteLine("Host telemetry unavailable.");
        return 1;
    }
}
if (args.Length == 1 && (args[0] is "read" or "prometheus"))
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    try
    {
        using var input = Console.OpenStandardInput();
        var buffer = new byte[RacHostTelemetryDocument.MaxBytes+1];
        var count = 0;
        while (count < buffer.Length)
        {
            var read = await input.ReadAsync(buffer.AsMemory(count),deadline.Token);
            if (read == 0) break;
            count += read;
        }
        var document=buffer.AsSpan(0,count).ToArray();
        if(args[0]=="prometheus")
            Console.WriteLine(string.Join("\n",RacHostPrometheusDocument.Render(document,DateTimeOffset.UtcNow)));
        else
        {
            var reading = RacHostTelemetryDocument.Decode(document,DateTimeOffset.UtcNow,TimeSpan.FromMinutes(2));
            Console.WriteLine(Encoding.UTF8.GetString(RacHostTelemetryDocument.Encode(reading)));
        }
        return 0;
    }
    catch (Exception ex) when (ex is ArgumentException or IOException or OperationCanceledException)
    {
        Console.Error.WriteLine("Host telemetry unavailable.");
        return 1;
    }
}
Console.Error.WriteLine("Usage: RAC.HostTelemetry collect <local drive root> | read | prometheus");
return 2;
