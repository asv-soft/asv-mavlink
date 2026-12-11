using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Asv.Common;
using Asv.IO;
using Asv.Mavlink.Common;
using ConsoleAppFramework;
using R3;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Asv.Mavlink.Shell;

public sealed class MissionProgressCommand
{
    private volatile string? _statusMarkup;

    /// <summary>
    /// Connects to a vehicle, optionally uploads a JSON mission preset, and monitors live mission progress.
    /// </summary>
    /// <param name="connection">-cs, MAVLink connection string, e.g. tcp://127.0.0.1:5760</param>
    /// <param name="preset">-p, Optional sample preset name (e.g. basic-rtl) or path to a JSON mission file to upload on start</param>
    /// <param name="start">-s, Arm the vehicle and start the mission automatically</param>
    /// <param name="refreshRate">-r, Console refresh interval in ms</param>
    /// <param name="cancellationToken">Cancellation token</param>
    [Command("mission-progress")]
    public async Task<int> RunAsync(
        string connection,
        string? preset = null,
        bool start = false,
        int refreshRate = 250,
        CancellationToken cancellationToken = default
    )
    {
        MissionPreset? loadedPreset = null;
        if (!string.IsNullOrWhiteSpace(preset))
        {
            try
            {
                loadedPreset = MissionPreset.Load(preset);
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]error:[/] {Markup.Escape(ex.Message)}");
                return 1;
            }
        }

        ShellCommandsHelper.CreateDeviceExplorer(connection, out var deviceExplorer);
        await using var explorerCleanup = deviceExplorer;

        var device = await ShellCommandsHelper.DeviceAwaiter(
            deviceExplorer,
            (uint)Math.Max(refreshRate, 200)
        );
        if (device is null)
        {
            AnsiConsole.MarkupLine("[red]error:[/] cannot connect to the device.");
            return 1;
        }

        var progressClient = device.GetMicroservice<IMissionProgressClient>();
        var missionClient = device.GetMicroservice<IMissionClientEx>();
        var missionStatusClient = device.GetMicroservice<IMissionStatusClient>();
        var positionClient = device.GetMicroservice<IPositionClientEx>();
        var gnssClient = device.GetMicroservice<IGnssClientEx>();
        var modeClient = device.GetMicroservice<IModeClient>();

        if (
            progressClient is null
            || missionClient is null
            || positionClient is null
            || gnssClient is null
            || modeClient is null
        )
        {
            AnsiConsole.MarkupLine(
                "[red]error:[/] selected device does not support IMissionProgressClient."
            );
            return 1;
        }

        try
        {
            if (loadedPreset is not null)
            {
                AnsiConsole.MarkupLine(
                    $"[cyan]Uploading preset '{Markup.Escape(loadedPreset.Name)}'...[/]"
                );
                await UploadPresetAsync(device, missionClient, positionClient, loadedPreset, cancellationToken);
            }
            else
            {
                AnsiConsole.MarkupLine("[cyan]Downloading mission from vehicle...[/]");
                await missionClient.Download(cancellationToken);
            }

            if (start)
            {
                AnsiConsole.MarkupLine("[cyan]Arming vehicle and starting mission...[/]");
                await StartMissionAsync(device, missionClient, positionClient, cancellationToken);
            }

            var intervalMs = Math.Max(refreshRate, 100);
            var canStart = device.GetMicroservice<IControlClient>() is not null;
            _statusMarkup = null;
            Task? startTask = null;

            try
            {
                await AnsiConsole
                    .Live(
                        BuildView(
                            device,
                            progressClient,
                            missionClient,
                            missionStatusClient,
                            positionClient,
                            gnssClient,
                            modeClient,
                            canStart
                        )
                    )
                    .AutoClear(false)
                    .StartAsync(async ctx =>
                    {
                        while (!cancellationToken.IsCancellationRequested)
                        {
                            if (IsStartKeyPressed() && startTask is not { IsCompleted: false })
                            {
                                startTask = StartMissionWithStatusAsync(
                                    device,
                                    missionClient,
                                    positionClient,
                                    cancellationToken
                                );
                            }

                            ctx.UpdateTarget(
                                BuildView(
                                    device,
                                    progressClient,
                                    missionClient,
                                    missionStatusClient,
                                    positionClient,
                                    gnssClient,
                                    modeClient,
                                    canStart
                                )
                            );
                            ctx.Refresh();
                            await Task.Delay(intervalMs, cancellationToken);
                        }
                    });
            }
            finally
            {
                if (startTask is not null)
                {
                    await startTask;
                }
            }

            return 0;
        }
        catch (OperationCanceledException)
        {
            AnsiConsole.MarkupLine("[grey]Stopped.[/]");
            return 0;
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]error:[/] {Markup.Escape(ex.Message)}");
            return 1;
        }
    }

    private async Task StartMissionWithStatusAsync(
        IClientDevice device,
        IMissionClientEx missionClient,
        IPositionClientEx positionClient,
        CancellationToken cancel
    )
    {
        _statusMarkup = "[cyan]Arming vehicle and starting mission...[/]";
        try
        {
            await StartMissionAsync(device, missionClient, positionClient, cancel);
            _statusMarkup = "[green]Mission started.[/]";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // Command is shutting down.
        }
        catch (Exception ex)
        {
            _statusMarkup = $"[red]Start failed:[/] {Markup.Escape(ex.Message)}";
        }
    }

    private IRenderable BuildView(
        IClientDevice device,
        IMissionProgressClient progressClient,
        IMissionClientEx missionClient,
        IMissionStatusClient? missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient,
        bool canStart
    )
    {
        var hint = canStart
            ? "[grey]Press [bold]S[/] to start mission | Ctrl+C to exit[/]"
            : "[grey]Press Ctrl+C to exit[/]";
        var status = _statusMarkup;
        var footer = string.IsNullOrEmpty(status)
            ? hint
            : $"{hint}  [grey]|[/]  {status}";

        return new Rows(
            BuildProgressPanel(progressClient.State.CurrentValue),
            BuildDiagnosticsPanel(
                device,
                missionClient,
                missionStatusClient,
                positionClient,
                gnssClient,
                modeClient
            ),
            BuildMissionTable(progressClient, missionClient, missionStatusClient),
            new Markup(footer)
        );
    }

    private static async Task UploadPresetAsync(
        IClientDevice device,
        IMissionClientEx missionClient,
        IPositionClientEx positionClient,
        MissionPreset preset,
        CancellationToken cancel
    )
    {
        var origin = await WaitForValidOriginAsync(positionClient, cancel);
        preset.ApplyTo(missionClient, origin, includeHome: device is ArduVehicleClientDevice);
        await missionClient.Upload(cancel);
        await missionClient.Download(cancel);
    }

    private static async Task StartMissionAsync(
        IClientDevice device,
        IMissionClientEx missionClient,
        IPositionClientEx positionClient,
        CancellationToken cancel
    )
    {
        var controlClient =
            device.GetMicroservice<IControlClient>()
            ?? throw new InvalidOperationException(
                "Cannot start mission: selected device does not support IControlClient."
            );
        if (missionClient.MissionItems.Count == 0)
        {
            throw new InvalidOperationException("Cannot start mission: vehicle has no mission items.");
        }

        await missionClient.SetCurrent(0, cancel);

        if (!positionClient.IsArmed.CurrentValue)
        {
            await controlClient.TakeOff(10, cancel);
            await positionClient.AltitudeAboveHome
                .Where(alt => alt >= 2.0)
                .FirstAsync(cancel)
                .WaitAsync(TimeSpan.FromSeconds(10), cancel);
        }
        else if (await controlClient.IsAutoMode(cancel))
        {
            await controlClient.SetGuidedMode(cancel);
        }

        await controlClient.SetAutoMode(cancel);
    }

    private static bool IsStartKeyPressed()
    {
        if (Console.IsInputRedirected)
        {
            return false;
        }

        var startPressed = false;
        while (Console.KeyAvailable)
        {
            if (Console.ReadKey(intercept: true).Key == ConsoleKey.S)
            {
                startPressed = true;
            }
        }

        return startPressed;
    }

    private static async Task<GeoPoint> WaitForValidOriginAsync(
        IPositionClientEx positionClient,
        CancellationToken cancel
    )
    {
        try
        {
            return await Observable
                .Merge(
                    positionClient.Home.Where(h => h.HasValue).Select(h => h!.Value),
                    positionClient.Current
                )
                .Where(IsValidOrigin)
                .FirstAsync(cancel)
                .WaitAsync(TimeSpan.FromSeconds(5), cancel);
        }
        catch (TimeoutException ex)
        {
            throw new InvalidOperationException(
                "Vehicle has no valid Home or GPS position yet to resolve relative mission coordinates.",
                ex
            );
        }
    }

    private static bool IsValidOrigin(GeoPoint point) =>
        double.IsFinite(point.Latitude)
        && double.IsFinite(point.Longitude)
        && point.Latitude is >= -90.0 and <= 90.0
        && point.Longitude is >= -180.0 and <= 180.0
        && (point.Latitude != 0.0 || point.Longitude != 0.0);

    private static Panel BuildProgressPanel(MissionProgressState? state)
    {
        var grid = new Grid();
        grid.AddColumn(new GridColumn().Width(18));
        grid.AddColumn();

        string header;
        IRenderable content;
        if (state is null)
        {
            header = "[bold green]Mission Progress (Asv.Drones view)[/]";
            grid.AddRow("[grey]Progress[/]", "[yellow]Not active (State = null)[/]");
            grid.AddRow("[grey]Remaining[/]", "-");
            grid.AddRow("[grey]Passed / Total[/]", "-");
            grid.AddRow("[grey]Remaining Time[/]", "-");
            content = grid;
        }
        else
        {
            var s = state.Value;
            var progressPercent = Math.Clamp(s.Progress, 0.0, 1.0) * 100.0;
            header =
                $"[bold green]Mission Progress (Asv.Drones view)[/] [bold]{progressPercent.ToString("F1", CultureInfo.InvariantCulture)}%[/]";

            var chart = new BreakdownChart()
                .HideTags()
                .AddItem("Passed", progressPercent, Color.Green)
                .AddItem("Remaining", 100.0 - progressPercent, Color.Grey);

            grid.AddRow("[grey]Remaining[/]", Markup.Escape(FormatDistance(s.RemainingDistance)));
            grid.AddRow(
                "[grey]Passed / Total[/]",
                Markup.Escape($"{FormatDistance(s.PassedDistance)} / {FormatDistance(s.MissionDistance)}")
            );
            grid.AddRow(
                "[grey]Remaining Time[/]",
                Markup.Escape(FormatRemainingTime(s.RemainingTime))
            );
            content = new Rows(chart, grid);
        }

        return new Panel(content)
            .Header(header)
            .Border(BoxBorder.Rounded)
            .Expand();
    }

    private static Panel BuildDiagnosticsPanel(
        IClientDevice device,
        IMissionClientEx missionClient,
        IMissionStatusClient? missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient
    )
    {
        var rawCurrent = missionStatusClient?.RawMissionCurrent.CurrentValue;
        var modeName = modeClient.CurrentMode.CurrentValue.Name;
        var armed = positionClient.IsArmed.CurrentValue;
        var synced = missionClient.IsSynced.CurrentValue;
        var speed = gnssClient.Main.GroundVelocity.CurrentValue;
        var speedText = double.IsFinite(speed)
            ? $"{speed.ToString("F2", CultureInfo.InvariantCulture)} m/s"
            : "-";
        var missionStateText = rawCurrent is null
            ? "NoPacket"
            : $"{rawCurrent.MissionState} (mode={rawCurrent.MissionMode})";
        var seqText = rawCurrent is null ? "-" : $"{rawCurrent.Seq} (total={rawCurrent.Total})";
        var reachedText = missionClient.Reached.CurrentValue.ToString(CultureInfo.InvariantCulture);

        var grid = new Grid();
        grid.AddColumn();
        grid.AddColumn();
        grid.AddColumn();

        grid.AddRow(
            $"[grey]Device:[/] {Markup.Escape(device.Id.ToString())}",
            $"[grey]Mode:[/] {Markup.Escape(modeName)}",
            $"[grey]Armed:[/] {(armed ? "[green]True[/]" : "[red]False[/]")}"
        );
        grid.AddRow(
            $"[grey]Synced:[/] {(synced ? "[green]True[/]" : "[yellow]False[/]")}",
            $"[grey]MissionState:[/] {Markup.Escape(missionStateText)}",
            $"[grey]Speed:[/] {Markup.Escape(speedText)}"
        );
        grid.AddRow(
            $"[grey]Seq:[/] {Markup.Escape(seqText)}",
            $"[grey]Reached:[/] {Markup.Escape(reachedText)}",
            string.Empty
        );

        return new Panel(grid)
            .Header("[bold blue]Diagnostics[/]")
            .Border(BoxBorder.Rounded)
            .Expand();
    }

    private static Table BuildMissionTable(
        IMissionProgressClient progressClient,
        IMissionClientEx missionClient,
        IMissionStatusClient? missionStatusClient
    )
    {
        var table = new Table()
            .Border(TableBorder.Rounded)
            .Expand()
            .Title("[bold]Mission Items[/]");

        table.AddColumn("Seq");
        table.AddColumn("Command");
        table.AddColumn("Frame");
        table.AddColumn("Location (Lat, Lon, Alt)");
        table.AddColumn("Status");

        var items = missionClient.MissionItems.ToArray();
        if (items.Length == 0)
        {
            table.AddRow("-", "[grey]No mission items[/]", "-", "-", "-");
            return table;
        }

        var rawCurrent = missionStatusClient?.RawMissionCurrent.CurrentValue;
        var currentSeq = rawCurrent?.Seq;
        var isCompleted =
            rawCurrent?.MissionState == MissionState.MissionStateComplete
            || (progressClient.State.CurrentValue is { Progress: >= 1.0, RemainingDistance: <= 0.0 });

        foreach (var item in items)
        {
            var loc = item.Location.Value;
            var locText = string.Format(
                CultureInfo.InvariantCulture,
                "{0:F6}, {1:F6}, {2:F1}m",
                loc.Latitude,
                loc.Longitude,
                loc.Altitude
            );

            string statusMarkup;
            if (isCompleted)
            {
                statusMarkup = "[green]DONE[/]";
            }
            else if (currentSeq.HasValue && item.Index == currentSeq.Value)
            {
                statusMarkup = "[bold yellow]> ACTIVE[/]";
            }
            else if (currentSeq.HasValue && item.Index < currentSeq.Value)
            {
                statusMarkup = "[green]PASSED[/]";
            }
            else
            {
                statusMarkup = "[grey]PENDING[/]";
            }

            table.AddRow(
                Markup.Escape(item.Index.ToString(CultureInfo.InvariantCulture)),
                Markup.Escape(item.Command.Value.ToString()),
                Markup.Escape(item.Frame.Value.ToString()),
                Markup.Escape(locText),
                statusMarkup
            );
        }

        return table;
    }

    private static string FormatDistance(double kilometers)
    {
        if (!double.IsFinite(kilometers))
        {
            return "-";
        }

        var meters = kilometers * 1000.0;
        return kilometers >= 1.0
            ? $"{kilometers.ToString("F2", CultureInfo.InvariantCulture)} km"
            : $"{meters.ToString("F2", CultureInfo.InvariantCulture)} m";
    }

    private static string FormatRemainingTime(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0.0 || seconds >= TimeSpan.MaxValue.TotalSeconds - 1)
        {
            return "-";
        }

        var ts = TimeSpan.FromSeconds(Math.Round(seconds));
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00}",
            (int)ts.TotalHours,
            ts.Minutes,
            ts.Seconds
        );
    }
}
