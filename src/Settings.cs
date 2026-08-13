// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Prisentrr;

[JsonSerializable(typeof(Dictionary<string, string>))]
partial class SettingsJsonContext : JsonSerializerContext
{
}

public static class Settings
{
    private static readonly string FilePath = Path.Combine(
        AppDomain.CurrentDomain.BaseDirectory, 
        "prisentrr.json");

    private static Dictionary<string, string> _data = new();

    static Settings()
    {
        Load();
    }

    public static void Load()
    {
        if (File.Exists(FilePath))
        {
            try
            {
                string json = File.ReadAllText(FilePath);
                _data = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.DictionaryStringString) ?? new();
            }
            catch
            {
                _data = new();
            }
        }
    }

    public static void Save()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        string json = JsonSerializer.Serialize(_data, SettingsJsonContext.Default.DictionaryStringString);
        File.WriteAllText(FilePath, json);
    }

    public static string Read(string key, string defaultValue = "")
    {
        if (_data.TryGetValue(key, out var value))
        {
            return value;
        }
        return defaultValue;
    }

    public static void Write(string key, string value)
    {
        _data[key] = value;
        Save();
    }
}