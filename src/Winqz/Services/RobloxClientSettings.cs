using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Winqz.Services;

/// <summary>
/// Applies the FPS cap and lowest-graphics choice to the installed Roblox client before launching.
/// FPS cap goes into ClientAppSettings.json (Roblox's own folder and Bloxstrap's, if present);
/// graphics level goes into GlobalBasicSettings_13.xml.
/// </summary>
public static partial class RobloxClientSettings
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static void Apply(int fpsCap, bool lowGraphics, Action<string>? log = null)
    {
        // 0 = no cap: remove any cap Winqz wrote earlier so Roblox uses its own default.
        foreach (var dir in ClientSettingsFolders())
        {
            try { WriteFpsCap(Path.Combine(dir, "ClientAppSettings.json"), fpsCap); }
            catch (Exception ex) { log?.Invoke($"Could not update FPS cap in {dir}: {ex.Message}"); }
        }

        if (lowGraphics)
        {
            try { SetLowestGraphics(); }
            catch (Exception ex) { log?.Invoke("Could not set lowest graphics: " + ex.Message); }
        }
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

    private static void SetLowestGraphics()
    {
        var file = Path.Combine(LocalAppData, "Roblox", "GlobalBasicSettings_13.xml");
        if (!File.Exists(file)) return;
        var xml = File.ReadAllText(file);
        xml = SavedQuality().Replace(xml, m => m.Groups[1].Value + "1" + m.Groups[2].Value);
        xml = GraphicsMode().Replace(xml, m => m.Groups[1].Value + "1" + m.Groups[2].Value);
        File.WriteAllText(file, xml);
    }

    [GeneratedRegex(@"(<token name=""SavedQualityLevel"">)\d+(</token>)")]
    private static partial Regex SavedQuality();

    [GeneratedRegex(@"(<int name=""GraphicsQualityLevel"">)\d+(</int>)")]
    private static partial Regex GraphicsMode();
}
