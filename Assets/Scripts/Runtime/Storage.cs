using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SensFinder
{
    [Serializable]
    public sealed class UserSettings
    {
        public string GameId = "cs2";
        public float Dpi = 800f;
        public float GameSens = 1.0f;
        public bool Quick;
        public double LastCm360;
        /// <summary>0 = cross, 1 = dot.</summary>
        public int CrosshairStyle;
        /// <summary>Dot diameter in pixels at 1080p.</summary>
        public float DotSize = 4f;
    }

    [Serializable]
    public sealed class SessionRecord
    {
        public string Date;
        public string GameId;
        public float Dpi;
        public double StartCm360;
        public double FinalCm360;
        public int BiasRounds;
        public int BracketRounds;
        public List<string> Notes = new List<string>();
    }

    [Serializable]
    sealed class HistoryFile
    {
        public List<SessionRecord> Sessions = new List<SessionRecord>();
    }

    /// <summary>Settings and history as JSON under Application.persistentDataPath.</summary>
    public static class Storage
    {
        static string Dir { get { return Application.persistentDataPath; } }
        static string SettingsPath { get { return Path.Combine(Dir, "settings.json"); } }
        static string HistoryPath { get { return Path.Combine(Dir, "history.json"); } }

        public static UserSettings LoadSettings()
        {
            return Load<UserSettings>(SettingsPath) ?? new UserSettings();
        }

        public static void SaveSettings(UserSettings s)
        {
            Save(SettingsPath, s);
        }

        public static List<SessionRecord> LoadHistory()
        {
            var h = Load<HistoryFile>(HistoryPath);
            return h != null && h.Sessions != null ? h.Sessions : new List<SessionRecord>();
        }

        public static void AppendHistory(SessionRecord rec)
        {
            var h = new HistoryFile { Sessions = LoadHistory() };
            h.Sessions.Add(rec);
            Save(HistoryPath, h);
        }

        /// <summary>Writes a CSV next to the settings and returns its path.</summary>
        public static string WriteExport(string csv)
        {
            string dir = Path.Combine(Dir, "exports");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
            File.WriteAllText(path, csv);
            return path;
        }

        static T Load<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonUtility.FromJson<T>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Debug.LogWarning("SensFinder: could not read " + path + ": " + e.Message);
                return null;
            }
        }

        static void Save(string path, object o)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(path, JsonUtility.ToJson(o, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("SensFinder: could not write " + path + ": " + e.Message);
            }
        }
    }
}
