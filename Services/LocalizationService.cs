using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace DiskMap.Services;

/// <summary>静态便捷入口，供 C# 动态构建的界面文本使用：L10n.Get(key) / L10n.Fmt(key, args)。</summary>
public static class L10n
{
    public static string Get(string key) => LocalizationService.Instance?.Get(key) ?? key;
    public static string Fmt(string key, params object[] args) => string.Format(Get(key), args);
}

public sealed class LanguageOption : INotifyPropertyChanged
{
    private string _code;
    private string _displayName;

    public string Code
    {
        get => _code;
        set
        {
            if (_code == value) return;
            _code = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Code)));
        }
    }

    public string DisplayName
    {
        get => _displayName;
        set
        {
            if (_displayName == value) return;
            _displayName = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;
    public override string ToString() => DisplayName;
}

public sealed class LocalizationService : INotifyPropertyChanged
{
    public const string SystemLanguage = "";
    private const string DefaultLanguageCode = "zh_CN";

    public static LocalizationService Instance { get; private set; }

    public LocalizationService()
    {
        Instance = this;
    }

    private readonly Dictionary<string, Dictionary<string, string>> _translations = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<LanguageOption> _languages = new ObservableCollection<LanguageOption>();
    private string _currentLanguage = DefaultLanguageCode;

    public event PropertyChangedEventHandler PropertyChanged;
    public event EventHandler LanguageChanged;

    public ObservableCollection<LanguageOption> Languages => _languages;
    public string CurrentLanguage => _currentLanguage;

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return key;
        if (_translations.TryGetValue(_currentLanguage, out Dictionary<string, string> current) && current.TryGetValue(key, out string value) && !string.IsNullOrEmpty(value)) return value;
        if (_translations.TryGetValue(DefaultLanguageCode, out Dictionary<string, string> fallback) && fallback.TryGetValue(key, out string fallbackValue) && !string.IsNullOrEmpty(fallbackValue)) return fallbackValue;
        return key;
    }

    public void Initialize(string requestedLanguage)
    {
        ReloadLanguages();
        string desired = string.IsNullOrEmpty(requestedLanguage) ? DetectSystemLanguage() : requestedLanguage;
        ApplyLanguage(desired);
    }

    public static string DetectSystemLanguage()
    {
        try
        {
            return CultureInfo.CurrentUICulture.Name.Replace('-', '_');
        }
        catch (Exception)
        {
            return DefaultLanguageCode;
        }
    }

    public void SetLanguage(string code)
    {
        ApplyLanguage(string.IsNullOrEmpty(code) ? DetectSystemLanguage() : code);
    }

    /// <summary>重新扫描 lang 目录，增量更新支持的语言列表与翻译；保留当前选中语言与下拉项对象。</summary>
    public void ReloadLanguages()
    {
        Dictionary<string, Dictionary<string, string>> loaded = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        List<LanguageOption> scanned = new List<LanguageOption>();
        string directory = Path.Combine(AppContext.BaseDirectory, "lang");
        if (!Directory.Exists(directory))
        {
            // 翻译目录不存在时静默降级为中文原文
        }
        else
        {
            foreach (string file in Directory.GetFiles(directory, "*.ts").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    XDocument document = XDocument.Load(file);
                    XElement root = document.Root;
                    if (root == null) continue;
                    string code = (string)root.Attribute("language");
                    if (string.IsNullOrEmpty(code)) code = Path.GetFileNameWithoutExtension(file);
                    code = code.Replace('-', '_');
                    Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (XElement context in root.Elements("context"))
                    {
                        foreach (XElement message in context.Elements("message"))
                        {
                            string source = (string)message.Element("source");
                            XElement translationNode = message.Element("translation");
                            if (string.IsNullOrEmpty(source) || translationNode == null) continue;
                            string type = (string)translationNode.Attribute("type");
                            if (type is "unfinished" or "vanished" or "obsolete") continue;
                            string translation = translationNode.Value;
                            if (string.IsNullOrEmpty(translation)) translation = source;
                            map[source] = translation;
                        }
                    }
                    string display = (string)root.Attribute("displayName");
                    if (string.IsNullOrEmpty(display) && map.TryGetValue("@LanguageName", out string name)) display = name;
                    if (string.IsNullOrEmpty(display)) display = code;
                    loaded[code] = map;
                    scanned.Add(new LanguageOption { Code = code, DisplayName = display });
                }
                catch (Exception)
                {
                    // 单个翻译文件损坏时跳过
                }
            }
        }

        _translations.Clear();
        foreach (KeyValuePair<string, Dictionary<string, string>> entry in loaded) _translations[entry.Key] = entry.Value;
        MergeLanguageOptions(scanned);

        if (!string.IsNullOrEmpty(_currentLanguage)
            && !string.Equals(_currentLanguage, SystemLanguage, StringComparison.OrdinalIgnoreCase)
            && !_translations.ContainsKey(_currentLanguage))
        {
            _currentLanguage = ResolveLanguage(_currentLanguage);
        }
        RaiseChanged();
    }

    private void MergeLanguageOptions(List<LanguageOption> scanned)
    {
        foreach (LanguageOption existing in _languages.ToList())
        {
            if (string.Equals(existing.Code, SystemLanguage, StringComparison.OrdinalIgnoreCase)) continue;
            if (!scanned.Any(option => string.Equals(option.Code, existing.Code, StringComparison.OrdinalIgnoreCase))) _languages.Remove(existing);
        }
        foreach (LanguageOption option in scanned)
        {
            LanguageOption existing = _languages.FirstOrDefault(item => string.Equals(item.Code, option.Code, StringComparison.OrdinalIgnoreCase));
            if (existing == null) _languages.Add(option);
            else if (!string.Equals(existing.DisplayName, option.DisplayName, StringComparison.Ordinal)) existing.DisplayName = option.DisplayName;
        }
        LanguageOption systemOption = _languages.FirstOrDefault(item => string.Equals(item.Code, SystemLanguage, StringComparison.OrdinalIgnoreCase));
        bool hasRealLanguage = _languages.Any(item => !string.Equals(item.Code, SystemLanguage, StringComparison.OrdinalIgnoreCase));
        if (hasRealLanguage && systemOption == null)
        {
            systemOption = new LanguageOption { Code = SystemLanguage, DisplayName = "跟随系统" };
            _languages.Insert(0, systemOption);
        }
        else if (!hasRealLanguage && systemOption != null)
        {
            _languages.Remove(systemOption);
            systemOption = null;
        }
        if (systemOption != null)
        {
            systemOption.DisplayName = Get("跟随系统");
            if (_languages.Count > 0 && !ReferenceEquals(_languages[0], systemOption))
            {
                _languages.Remove(systemOption);
                _languages.Insert(0, systemOption);
            }
        }
    }

    private void ApplyLanguage(string desired)
    {
        string resolved = ResolveLanguage(desired);
        if (string.Equals(resolved, _currentLanguage, StringComparison.OrdinalIgnoreCase) && _translations.Count > 0)
        {
            RaiseChanged();
            return;
        }
        _currentLanguage = resolved;
        RaiseChanged();
    }

    private string ResolveLanguage(string desired)
    {
        if (_translations.Count == 0) return DefaultLanguageCode;
        if (string.IsNullOrEmpty(desired))
        {
            string system = DetectSystemLanguage();
            if (_translations.ContainsKey(system)) return system;
            string prefix = system.Split('_')[0];
            foreach (string code in _translations.Keys)
            {
                if (string.Equals(code.Split('_')[0], prefix, StringComparison.OrdinalIgnoreCase)) return code;
            }
            return DefaultLanguageCode;
        }
        if (_translations.ContainsKey(desired)) return desired;
        string desiredPrefix = desired.Split('_')[0];
        foreach (string code in _translations.Keys)
        {
            if (string.Equals(code.Split('_')[0], desiredPrefix, StringComparison.OrdinalIgnoreCase)) return code;
        }
        return DefaultLanguageCode;
    }

    private void RaiseChanged()
    {
        LanguageOption systemOption = _languages.FirstOrDefault(item => string.Equals(item.Code, SystemLanguage, StringComparison.OrdinalIgnoreCase));
        if (systemOption != null) systemOption.DisplayName = Get("跟随系统");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Languages)));
        foreach (string key in _translations.Values.SelectMany(map => map.Keys).Distinct())
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(key));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("[" + key + "]"));
        }
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}
