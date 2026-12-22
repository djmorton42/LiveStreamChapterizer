using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace LiveStreamChapterizer;

/// <summary>Remembers the form's last values between runs (stored in the user's application-data folder).</summary>
public sealed class AppSettings
{
    public string VideoUrl { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string ResultsFolder { get; set; } = "";
    public string TimeZoneId { get; set; } = "";
    public int LeadInSeconds { get; set; }

    /// <summary>Timing corrections by YouTube video id: they belong to one recording.</summary>
    public Dictionary<string, List<SavedCorrection>> Corrections { get; set; } = new();

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LiveStreamChapterizer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception)
        {
            // Corrupt or unreadable settings: start fresh.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Settings are a convenience; never fail the app over them.
        }
    }
}

public sealed class SavedCorrection
{
    public string RaceId { get; set; } = "";

    /// <summary>As typed: H:MM:SS or a YouTube link with t=.</summary>
    public string GunAt { get; set; } = "";
}
