using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using LiveStreamChapterizer.Core;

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

    /// <summary>Every video worked on, until it is removed from the list.</summary>
    public List<RecentVideo> RecentVideos { get; set; } = [];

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
            // Unreadable settings: start fresh, but keep the file. It may hold years of recent videos and corrections,
            // and the next save would otherwise overwrite it.
            try
            {
                File.Move(FilePath, $"{FilePath}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}");
            }
            catch (Exception)
            {
                // Leave it where it is.
            }
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Write a new file, then swap it in: a crash part-way leaves the old settings whole.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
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
