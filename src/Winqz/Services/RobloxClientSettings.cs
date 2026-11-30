using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Winqz.Models;

namespace Winqz.Services;

/// <summary>
/// Applies the FPS cap and lowest-graphics choice to the installed Roblox client before launching.
/// FPS cap goes into ClientAppSettings.json (Roblox's own folder and Bloxstrap's, if present);
/// graphics level goes into GlobalBasicSettings_13.xml.
/// </summary>
public static partial class RobloxClientSettings
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static void Apply(int fpsCap, bool lowGraphics, AppSettings settings, Action<string>? log = null)
    {
        // 0 = no cap: remove any cap Winqz wrote earlier so Roblox uses its own default.
        foreach (var dir in ClientSettingsFolders())
        {
            try { WriteFpsCap(Path.Combine(dir, "ClientAppSettings.json"), fpsCap); }
            catch (Exception ex) { log?.Invoke($"Could not update FPS cap in {dir}: {ex.Message}"); }
        }

        try { UpdateBasicSettings(fpsCap, lowGraphics, settings); }
        catch (Exception ex) { log?.Invoke("Could not set Roblox graphics/FPS: " + ex.Message); }
    }

    private static IEnumerable<string> ClientSettingsFolders()
    {
        var versions = Path.Combine(LocalAppData, "Roblox", "Versions");
        if (Directory.Exists(versions))
        {
            foreach (var v in Directory.GetDirectories(versions))
                if (File.Exists(Path.Combine(v, "RobloxPlayerBeta.exe")))
                    yield return Directory.CreateDirectory(Path.Combine(v, "ClientSettings")).FullName;
        }

        var bloxstrap = Path.Combine(LocalAppData, "Bloxstrap", "Modifications");
        if (Directory.Exists(bloxstrap))
            yield return Directory.CreateDirectory(Path.Combine(bloxstrap, "ClientSettings")).FullName;
    }

    private static void WriteFpsCap(string file, int fps)
    {
        if (fps <= 0 && !File.Exists(file)) return;
        JsonObject json;
        try { json = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new() : new(); }
        catch { json = new(); }
        if (fps > 0) json["DFIntTaskSchedulerTargetFps"] = fps;
        else if (!json.Remove("DFIntTaskSchedulerTargetFps")) return;
        File.WriteAllText(file, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Graphics level and Roblox's own "Maximum frame rate". Your own frame rate choice is put back when there is no cap.</summary>
    private static void UpdateBasicSettings(int fps, bool lowGraphics, AppSettings settings)
    {
        var file = Path.Combine(LocalAppData, "Roblox", "GlobalBasicSettings_13.xml");
        if (!File.Exists(file)) return;
        var xml = File.ReadAllText(file);
        var before = xml;
        if (lowGraphics)
        {
            xml = SavedQuality().Replace(xml, m => m.Groups[1].Value + "1" + m.Groups[2].Value);
            xml = GraphicsMode().Replace(xml, m => m.Groups[1].Value + "1" + m.Groups[2].Value);
        }
        var current = FrameCap().Match(xml);
        if (current.Success)
        {
            int? wanted = fps > 0 ? fps : settings.OriginalFrameCap;
            if (fps > 0) settings.OriginalFrameCap ??= int.Parse(current.Groups[2].Value);
            else settings.OriginalFrameCap = null;
            if (wanted is { } cap) xml = FrameCap().Replace(xml, m => m.Groups[1].Value + cap + m.Groups[3].Value);
        }
        // Mute: volume 0 while on; your own volume comes back when it's turned off.
        var volume = Volume().Match(xml);
        if (volume.Success)
        {
            string? wantedVolume = null;
            if (settings.MuteRoblox)
            {
                if (volume.Groups[2].Value != "0") settings.OriginalVolume ??= volume.Groups[2].Value;
                wantedVolume = "0";
            }
            else if (settings.OriginalVolume is { } saved)
            {
                wantedVolume = saved;
                settings.OriginalVolume = null;
            }
            if (wantedVolume != null) xml = Volume().Replace(xml, m => m.Groups[1].Value + wantedVolume + m.Groups[3].Value);
        }

        if (xml == before) return;
        for (var attempt = 1; ; attempt++)
        {
            try { File.WriteAllText(file, xml); return; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(80); } // another window is saving it
        }
    }

    [GeneratedRegex(@"(<token name=""SavedQualityLevel"">)\d+(</token>)")]
    private static partial Regex SavedQuality();

    [GeneratedRegex(@"(<float name=""MasterVolume"">)([0-9.eE+-]+)(</float>)")]
    private static partial Regex Volume();

    [GeneratedRegex(@"(<int name=""FramerateCap"">)(-?\d+)(</int>)")]
    private static partial Regex FrameCap();

    [GeneratedRegex(@"(<int name=""GraphicsQualityLevel"">)\d+(</int>)")]
    private static partial Regex GraphicsMode();
}
