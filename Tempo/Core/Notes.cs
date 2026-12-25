using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Tempo.Core
{
    public enum NoteKind { Text, Image, Board }

    /// <summary>A movable titled block on a board (text or a picture).</summary>
    public partial class BoardBlock : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        [ObservableProperty] private string _title = "Block";
        [ObservableProperty] private bool _isImage;
        [ObservableProperty] private string _text = "";
        [ObservableProperty] private string _image;
        [ObservableProperty] private double _x = 24;
        [ObservableProperty] private double _y = 24;
        [ObservableProperty] private double _w = 180;
        /// <summary>Height of the card. The name label sits above it.</summary>
        [ObservableProperty] private double _h = 130;
        /// <summary>What the block is: a card (text or picture), a bare heading, or a section that holds other blocks.</summary>
        [ObservableProperty] private BlockShape _shape;
        /// <summary>Colour tag, e.g. "Red" (see BoardColors), or null.</summary>
        [ObservableProperty] private string _color;
        [ObservableProperty] private double _textSize = 13;
    }

    public enum BlockShape { Card, Heading, Section }

    /// <summary>A line drawn between two blocks on a board.</summary>
    public class BoardLink
    {
        public Guid From { get; set; }
        public Guid To { get; set; }
    }

    /// <summary>One entry in a file: a titled text note, a titled picture, or a board of blocks.</summary>
    public partial class NoteItem : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        [ObservableProperty] private NoteKind _kind;
        [ObservableProperty] private string _title = "";
        [ObservableProperty] private string _text = "";
        /// <summary>Formatted version of Text (see RichText in Views/NoteFormat.cs; RTF in notes from 1.2 and older). Text keeps the plain words.</summary>
        [ObservableProperty] private string _rich;
        [ObservableProperty] private string _image;
        [ObservableProperty] private double _boardHeight = 560;
        /// <summary>Where the board was left: zoom (0 = not opened yet, fit everything) and the canvas point at the top-left.</summary>
        public double BoardZoom { get; set; }
        public double BoardX { get; set; }
        public double BoardY { get; set; }
        public ObservableCollection<BoardBlock> Blocks { get; set; } = new ObservableCollection<BoardBlock>();
        /// <summary>This board is open big, over the page.</summary>
        [ObservableProperty] [property: JsonIgnore] private bool _isBoardOpen;
        public ObservableCollection<BoardLink> Links { get; set; } = new ObservableCollection<BoardLink>();
    }

    public partial class NoteFile : ObservableObject
    {
        /// <summary>Ticked while picking several to delete.</summary>
        [ObservableProperty] [property: JsonIgnore] private bool _isPicked;
        public Guid Id { get; set; } = Guid.NewGuid();
        [ObservableProperty] private string _name = "New file";
        public ObservableCollection<NoteItem> Items { get; set; } = new ObservableCollection<NoteItem>();
        [ObservableProperty] [property: JsonIgnore] private bool _isSelected;
        [ObservableProperty] [property: JsonIgnore] private bool _isMatch = true;

        public bool Contains(string q) =>
            Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            Items.Any(i => (i.Title ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (i.Text ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                           || i.Blocks.Any(b => (b.Title ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (b.Text ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)));
    }

    public partial class NoteFolder : ObservableObject
    {
        /// <summary>Ticked while picking several to delete.</summary>
        [ObservableProperty] [property: JsonIgnore] private bool _isPicked;
        public Guid Id { get; set; } = Guid.NewGuid();
        [ObservableProperty] private string _name = "New game";
        public ObservableCollection<NoteFile> Files { get; set; } = new ObservableCollection<NoteFile>();
        [ObservableProperty] private bool _isExpanded = true;
        [ObservableProperty] [property: JsonIgnore] private bool _isSelected;
        /// <summary>Process name of the game this folder belongs to (e.g. "eldenring"), or null.</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasGame))] private string _gameExe;
        [ObservableProperty] [property: JsonIgnore] private bool _isGameRunning;
        [ObservableProperty] [property: JsonIgnore] private bool _isMatch = true;
        [JsonIgnore] public bool HasGame => !string.IsNullOrEmpty(GameExe);
        /// <summary>File name of the game's icon in notes\icons, or null to show a folder icon.</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(IconImage), nameof(HasIcon))] private string _gameIcon;
        [JsonIgnore] public bool HasIcon => IconImage != null;
        [JsonIgnore] public System.Windows.Media.ImageSource IconImage
        {
            get
            {
                if (string.IsNullOrEmpty(GameIcon) || !HasGame) return null;
                try
                {
                    var path = Path.Combine(NotesStore.IconsFolder, GameIcon);
                    if (!File.Exists(path)) return null;
                    var b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(path); b.EndInit(); b.Freeze();
                    return b;
                }
                catch { return null; }
            }
        }
        partial void OnGameExeChanged(string value) { OnPropertyChanged(nameof(IconImage)); OnPropertyChanged(nameof(HasIcon)); }
    }

    public class NotesData
    {
        public int Version { get; set; } = 1; // 2 since Tempo 1.3 (canvas boards)
        public ObservableCollection<NoteFolder> Folders { get; set; } = new ObservableCollection<NoteFolder>();
    }

    /// <summary>Notes live next to the macros: %AppData%\Tempo\notes\notes.json, pictures in notes\images.</summary>
    public static class NotesStore
    {
        public static string Folder => Path.Combine(Storage.Folder, "notes");
        public static string ImagesFolder => Path.Combine(Folder, "images");
        public static string IconsFolder => Path.Combine(Folder, "icons");
        public static string DataFile => Path.Combine(Folder, "notes.json");

        public static NotesData Load()
        {
            try
            {
                if (File.Exists(DataFile))
                {
                    var data = JsonSerializer.Deserialize<NotesData>(File.ReadAllText(DataFile), Storage.Options) ?? new NotesData();
                    if (data.Version < 2)
                    {
                        // first start with the new notes: keep an untouched copy of the old file
                        var copy = Path.Combine(Folder, "notes.before-1.3.json");
                        try { if (!File.Exists(copy)) File.Copy(DataFile, copy); } catch { }
                        Upgrade(data);
                    }
                    return data;
                }
            }
            catch
            {
                try { File.Copy(DataFile, DataFile + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { }
            }
            return new NotesData { Version = 2 };
        }

        /// <summary>Boards from 1.2 and older: a block with only a name showed as a small label, so it becomes a heading.</summary>
        private static void Upgrade(NotesData data)
        {
            foreach (var b in data.Folders.SelectMany(f => f.Files).SelectMany(f => f.Items).SelectMany(i => i.Blocks))
            {
                if (b.IsImage && !string.IsNullOrEmpty(b.Image) || !b.IsImage && !string.IsNullOrWhiteSpace(b.Text)) continue;
                b.IsImage = false; b.Shape = BlockShape.Heading; b.Text = b.Title; b.TextSize = 14; b.H = 32;
            }
            data.Version = 2;
        }

        public static string Serialize(NotesData d) => JsonSerializer.Serialize(d, Storage.Options);

        public static void Save(string json)
        {
            Directory.CreateDirectory(Folder);
            var tmp = DataFile + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(DataFile)) File.Replace(tmp, DataFile, DataFile + ".bak");
            else File.Move(tmp, DataFile);
        }

        /// <summary>Saves a pasted picture as PNG and returns its file name.</summary>
        public static string SaveImage(BitmapSource bmp)
        {
            Directory.CreateDirectory(ImagesFolder);
            var name = Guid.NewGuid().ToString("N") + ".png";
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(Path.Combine(ImagesFolder, name))) enc.Save(fs);
            return name;
        }

        /// <summary>Copies a picture file into Tempo's notes folder and returns its new name.</summary>
        public static string ImportImage(string path)
        {
            Directory.CreateDirectory(ImagesFolder);
            var name = Guid.NewGuid().ToString("N") + Path.GetExtension(path).ToLowerInvariant();
            File.Copy(path, Path.Combine(ImagesFolder, name));
            return name;
        }

        // ---------- sharing folders ----------
        // A .tempo-notes file is a zip: notes.json (the chosen folders) plus their pictures in images/.

        /// <summary>Pictures inside formatted text.</summary>
        private static readonly System.Text.RegularExpressions.Regex InlinePic = new("<img src=\"([^\"]*)\"");

        public static void Export(string path, System.Collections.Generic.IEnumerable<NoteFolder> folders)
        {
            var data = new NotesData { Version = 2 };
            foreach (var f in folders) data.Folders.Add(f);
            var json = Serialize(data);
            var pics = new System.Collections.Generic.HashSet<string>();
            foreach (var f in data.Folders) foreach (var file in f.Files) foreach (var it in file.Items)
            {
                if (!string.IsNullOrEmpty(it.Image)) pics.Add(it.Image);
                foreach (System.Text.RegularExpressions.Match m in InlinePic.Matches(it.Rich ?? "")) pics.Add(m.Groups[1].Value);
                foreach (var b in it.Blocks) if (!string.IsNullOrEmpty(b.Image)) pics.Add(b.Image);
            }
            var tmp = path + ".tmp";
            using (var zip = System.IO.Compression.ZipFile.Open(tmp, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("notes.json").Open())) w.Write(json);
                foreach (var pic in pics)
                {
                    var src = PathOf(pic);
                    if (File.Exists(src)) zip.CreateEntryFromFile(src, "images/" + pic, System.IO.Compression.CompressionLevel.NoCompression);
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Reads a .tempo-notes file. Pictures get fresh names so nothing already here is overwritten.</summary>
        public static System.Collections.Generic.List<NoteFolder> Import(string path)
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(path);
            var entry = zip.GetEntry("notes.json") ?? throw new InvalidDataException("This isn't a Tempo notes file.");
            NotesData data;
            using (var r = new StreamReader(entry.Open())) data = JsonSerializer.Deserialize<NotesData>(r.ReadToEnd(), Storage.Options);
            if (data == null) throw new InvalidDataException("This isn't a Tempo notes file.");
            if (data.Version < 2) Upgrade(data);

            Directory.CreateDirectory(ImagesFolder);
            var renamed = new System.Collections.Generic.Dictionary<string, string>();
            string Map(string pic)
            {
                if (string.IsNullOrEmpty(pic)) return pic;
                if (renamed.TryGetValue(pic, out var done)) return done;
                var safe = Path.GetFileName(pic);
                var ext = Path.GetExtension(safe).ToLowerInvariant();
                var e = zip.GetEntry("images/" + safe);
                string result = null;
                if (e != null && e.Length < 60_000_000 && ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp")
                {
                    result = Guid.NewGuid().ToString("N") + ext;
                    e.ExtractToFile(Path.Combine(ImagesFolder, result));
                }
                return renamed[pic] = result;
            }
            foreach (var f in data.Folders)
            {
                f.Id = Guid.NewGuid();
                foreach (var file in f.Files)
                {
                    file.Id = Guid.NewGuid();
                    foreach (var it in file.Items)
                    {
                        it.Image = Map(it.Image);
                        if (it.Rich?.StartsWith("<note") == true) it.Rich = InlinePic.Replace(it.Rich, m => $"<img src=\"{Map(m.Groups[1].Value)}\"");
                        foreach (var b in it.Blocks) b.Image = Map(b.Image);
                    }
                }
            }
            return new System.Collections.Generic.List<NoteFolder>(data.Folders);
        }

        public static string PathOf(string name) => string.IsNullOrEmpty(name) ? null : Path.Combine(ImagesFolder, Path.GetFileName(name));

        /// <summary>Loads a picture without keeping the file locked.</summary>
        public static BitmapImage LoadBitmap(string name)
        {
            var p = PathOf(name);
            if (p == null || !File.Exists(p)) return null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.UriSource = new Uri(p);
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        }
    }
}
