using AudioHQ.Cli;
using AudioHQ.Core;
using NAudio.CoreAudioApi;

Console.WriteLine($"AudioHQ CLI v{AppVersion.Display}");
if (!CliArguments.TryParse(args, out var options, out var error))
{
    Console.Error.WriteLine(error);
    CliUsage.Write(Console.Error);
    return CliExitCodes.Usage;
}
if (options.ShowHelp)
{
    CliUsage.Write(Console.Out);
    return CliExitCodes.Success;
}

try
{
    var devices = AudioDevices.GetActiveRenderDevices();
    try
    {
        if (devices.Count < 2)
            throw new InvalidOperationException("Connect a default output and a separate mirror device.");
        using var source = AudioDevices.GetDefaultRender();
        Console.WriteLine($"Windows default output: {source.FriendlyName}");
        for (int i = 0; i < devices.Count; i++)
            Console.WriteLine($"  [{i}] {devices[i].FriendlyName}{(devices[i].ID == source.ID ? " (source)" : "")}");

        while (true)
        {
            int index;
            if (options.TargetIndex is int requested) index = requested;
            else
            {
                Console.Write("Pick target output index (q to quit): ");
                var input = Console.ReadLine();
                if (input is null || input.Trim().Equals("q", StringComparison.OrdinalIgnoreCase))
                    return CliExitCodes.Success;
                if (!CliArguments.TryParseIndex(input, out index)) index = -1;
            }

            if (index < 0 || index >= devices.Count || devices[index].ID == source.ID)
            {
                Console.Error.WriteLine($"Pick an output from 0 to {devices.Count - 1} other than the source.");
                if (options.TargetIndex.HasValue) return CliExitCodes.Usage;
                continue;
            }

            try
            {
                Mirror(source.ID, devices[index].ID, devices[index].FriendlyName);
                return CliExitCodes.Success;
            }
            catch (Exception ex) when (options.TargetIndex is null)
            {
                Console.Error.WriteLine($"Cannot mirror: {AudioErrorMessages.Describe(ex)}");
            }
        }
    }
    finally
    {
        foreach (var device in devices) Release(device);
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"AudioHQ: {AudioErrorMessages.Describe(ex)}");
    return CliExitCodes.Failure;
}

static void Mirror(string sourceId, string targetId, string name)
{
    using var engine = new MirrorEngine();
    engine.StartMirror(sourceId, targetId);
    Console.WriteLine($"Mirroring to {name}. Press Enter to stop.");
    Console.ReadLine();
}

static void Release(MMDevice device)
{
    try { device.Dispose(); }
    catch (Exception ex) { Log.Write($"CLI device cleanup failed: {ex.Message}"); }
}
