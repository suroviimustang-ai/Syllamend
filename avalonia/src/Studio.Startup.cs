using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed record Preferences(bool Russian = false, bool AutoScale = true, string? Vosk = null,
    string? Folder = null, int BackupSeconds = 60)
{
    public static Preferences Load(string file)
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }
}

internal sealed partial class Studio
{
    // QA windows never load or modify the user's preferences.
    private string? preferenceFile;
    private string? lastFolder;

    private void LoadPreferences()
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(folder))
            return;
        preferenceFile = Path.Combine(folder, "Syllamend-Avalonia", "preferences.json");
        var prefs = Preferences.Load(preferenceFile);
        ru = prefs.Russian;
        engine.Language = ru ? "ru" : "en";
        engine.CustomVosk = prefs.Vosk;
        lastFolder = prefs.Folder;
        if (BackupIntervals.Contains(prefs.BackupSeconds)) backupSeconds = prefs.BackupSeconds;
        timeline.SetAutoScale(prefs.AutoScale);
    }

    private void SavePreferences()
    {
        if (preferenceFile == null)
            return;
        try { new Preferences(ru, timeline.AutoScale, engine.CustomVosk, lastFolder, backupSeconds).Save(preferenceFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell(T("Could not save preferences. ", "Не удалось сохранить настройки. ") + e.Message, true);
        }
    }

    private void ShowStartup()
    {
        var brand = new Image { Source = logo, Width = 90, Height = 90 };
        var identity = Rows("51,24", 3, Text("Syllamend", 35, Ink, true),
            Text(T("Speech cleanup and transcription", "Очистка речи и расшифровка"), 14, Muted));
        identity.VerticalAlignment = VerticalAlignment.Center;
        var badge = Box(Text("0.6   PREVIEW", 11, Mint, true), Tinted, new(10, 4), 6);
        var action = Text(T("Opening the recording…", "Открываю запись…"), 13, Muted);
        var progress = new ProgressBar { IsIndeterminate = true, Height = 3, Foreground = Mint, Background = Edge };
        var card = Rows("*,4,24", 18, Columns("90,*", 22, brand, identity), progress,
            Columns("*,Auto", 8, action, badge));
        Sheet(Box(card, PanelBg, new(13, 8)), 482, 230);
    }
}
