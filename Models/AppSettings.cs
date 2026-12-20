using System;
using System.IO;
using System.Text.Json;
using DiskMap.Services;

namespace DiskMap.Models;

public sealed class AppSettings
{
    public string LastPath { get; set; } = string.Empty;
    public string LastFilter { get; set; } = string.Empty;
    public int Threads { get; set; } = 0; // 0 = auto
    public int Theme { get; set; } = 0;   // 0 = system, 1 = light, 2 = dark
    public int RefreshFps { get; set; } = 10;
    public string Language { get; set; } = LocalizationService.SystemLanguage; // "" = 跟随系统
    public int DetailMode { get; set; } = 0; // 0 = 悬停时显示详情, 1 = 点击时显示详情
    public bool ShowFreeSpace { get; set; } = false; // 是否在盘符根视图显示剩余空间占位
    public bool CheckForUpdates { get; set; } = true; // 启动时自动检查更新

    private static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskMap");

    private static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                if (s != null)
                {
                    s.Threads = Math.Clamp(s.Threads, 0, 64);
                    s.Theme = Math.Clamp(s.Theme, 0, 2);
                    s.RefreshFps = Math.Clamp(s.RefreshFps <= 0 ? 10 : s.RefreshFps, 1, 60);
                    s.DetailMode = Math.Clamp(s.DetailMode, 0, 1);
                    return s;
                }
            }
        }
        catch
        {
            // ignore corrupt settings
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // ignore save failures
        }
    }
}
