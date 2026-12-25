using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tempo.Core
{
    /// <summary>Saves and loads macros to %AppData%\Tempo\tempo.json, and handles import/export files.</summary>
    public static class Storage
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
            PropertyNameCaseInsensitive = true
        };

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tempo");
        public static string DataFile => Path.Combine(Folder, "tempo.json");

        public static AppData Load()
        {
            try
            {
                if (File.Exists(DataFile))
                {
                    var data = JsonSerializer.Deserialize<AppData>(File.ReadAllText(DataFile), Options);
                    if (data != null) return data;
                }
            }
            catch
            {
                // Keep a copy of an unreadable file instead of overwriting it.
                try { File.Copy(DataFile, DataFile + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
            }
            return null;
        }

        public static void Save(AppData data)
        {
            Directory.CreateDirectory(Folder);
            string tmp = DataFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
            if (File.Exists(DataFile)) File.Replace(tmp, DataFile, DataFile + ".bak");
            else File.Move(tmp, DataFile);
        }

        public static Macro CloneMacro(Macro m)
        {
            var json = JsonSerializer.Serialize(m, Options);
            return JsonSerializer.Deserialize<Macro>(json, Options);
        }

        private class ExportFile
        {
            public string App { get; set; } = "Tempo";
            public int Version { get; set; } = 1;
            public List<Macro> Macros { get; set; } = new();
        }

        public static void Export(string path, IEnumerable<Macro> macros)
        {
            var f = new ExportFile { Macros = macros.ToList() };
            File.WriteAllText(path, JsonSerializer.Serialize(f, Options));
        }

        public static List<Macro> Import(string path)
        {
            string text = File.ReadAllText(path);
            List<Macro> list = null;
            try { list = JsonSerializer.Deserialize<ExportFile>(text, Options)?.Macros; } catch { }
            if (list == null || list.Count == 0)
            {
                try { var one = JsonSerializer.Deserialize<Macro>(text, Options); if (one != null) list = new List<Macro> { one }; } catch { }
            }
            if (list == null || list.Count == 0) throw new InvalidDataException("This file doesn't contain any Tempo macros.");
            foreach (var m in list) { m.Id = Guid.NewGuid(); m.Armed = false; }
            return list;
        }
    }
}
