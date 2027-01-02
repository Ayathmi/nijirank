using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nijirank.Features.Tracking
{
    // A CLI test session has a blank, process-local profile unless explicitly launched with --saved.
    // Unity's PlayerPrefs are shared by all instances of the same product.
    internal static class CliPreferences
    {
        internal static readonly bool Isolated = !Application.isEditor &&
            Environment.GetEnvironmentVariable("NIJIRANK_CLI_MODE") == "isolated";
        static readonly Dictionary<string, object> Values = new();

        public static bool HasKey(string key) => Isolated ? Values.ContainsKey(key) : PlayerPrefs.HasKey(key);
        public static string GetString(string key, string fallback = "") => !Isolated ? PlayerPrefs.GetString(key, fallback) :
            Values.TryGetValue(key, out var v) && v is string s ? s : fallback;
        public static int GetInt(string key, int fallback) => !Isolated ? PlayerPrefs.GetInt(key, fallback) :
            Values.TryGetValue(key, out var v) && v is int i ? i : fallback;

        public static void SetString(string key, string value)
        {
            if (Isolated) Values[key] = value;
            else PlayerPrefs.SetString(key, value);
        }

        public static void SetInt(string key, int value)
        {
            if (Isolated) Values[key] = value;
            else PlayerPrefs.SetInt(key, value);
        }

        public static void Save()
        {
            if (!Isolated) PlayerPrefs.Save();
        }
    }
}
