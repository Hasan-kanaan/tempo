using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>The Notes section: game folders, named files, and their text / picture / board entries.</summary>
    public partial class NotesViewModel : ObservableObject, IPickHost
    {
        public NotesData Data { get; }
        [ObservableProperty] private NoteFolder _selectedFolder;
        [ObservableProperty] private NoteFile _selectedFile;
        [ObservableProperty] private string _search = "";

        partial void OnSearchChanged(string value)
        {
            var q = (value ?? "").Trim();
            foreach (var f in Data.Folders)
            {
                bool folderHit = q.Length == 0 || f.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (f.GameExe ?? "").Contains(q, StringComparison.OrdinalIgnoreCase);
                bool any = false;
                foreach (var file in f.Files)
                {
                    file.IsMatch = folderHit || file.Contains(q);
                    any |= file.IsMatch;
                }
                f.IsMatch = folderHit || any;
                if (q.Length > 0 && any) f.IsExpanded = true;
            }
        }

        /// <summary>Set by the view: asks the user to confirm a delete.</summary>
        public Func<string, string, bool> Confirm { get; set; } = (t, m) => true;
        public Action<string> Toast { get; set; } = _ => { };
        /// <summary>Set by the view: lets the user pick folders to export.</summary>
        public Func<System.Collections.Generic.List<NoteFolder>, System.Collections.Generic.List<NoteFolder>> PickFolders { get; set; }
        /// <summary>Set by the view: lets the user pick a running game. Returns its process name.</summary>
        public Func<string> PickGame { get; set; }
        private readonly DispatcherTimer _gameTimer;
        /// <summary>A linked game started or stopped.</summary>
        public event Action GamesChanged;

        private string _lastSaved;
        private readonly DispatcherTimer _saveTimer;

        public NotesViewModel()
        {
            Data = NotesStore.Load();
            _lastSaved = NotesStore.Serialize(Data);
            // Cheap autosave: every 2 s, write only if something changed.
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _saveTimer.Tick += (s, e) => SaveIfChanged();
            _saveTimer.Start();
            // Every few seconds, mark folders whose game is running.
            _gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _gameTimer.Tick += (s, e) => CheckGames();
            _gameTimer.Start();
            CheckGames();
            // open on something: the folder of the game being played, else the first one
            var first = Data.Folders.FirstOrDefault(f => f.IsGameRunning) ?? Data.Folders.FirstOrDefault();
            if (first != null) { SelectedFolder = first; first.IsSelected = true; }
        }

        private readonly System.Collections.Generic.HashSet<string> _iconTried = new(StringComparer.OrdinalIgnoreCase);

        private void CheckGames()
        {
            if (!Data.Folders.Any(f => f.HasGame)) { foreach (var f in Data.Folders) f.IsGameRunning = false; return; }
            var running = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in System.Diagnostics.Process.GetProcesses()) { try { running.Add(p.ProcessName); } catch { } finally { p.Dispose(); } }
            bool changed = false;
            foreach (var f in Data.Folders)
            {
                bool now = f.HasGame && running.Contains(f.GameExe);
                if (now != f.IsGameRunning) { f.IsGameRunning = now; changed = true; }
                // pick up the game's icon the first time we see it running
                if (now && f.IconImage == null && _iconTried.Add(f.GameExe)) { var icon = Core.GameNames.SaveIcon(f.GameExe); if (icon != null) { f.GameIcon = null; f.GameIcon = icon; } }
            }
            if (changed) GamesChanged?.Invoke();
        }

        [RelayCommand]
        private void LinkGame(NoteFolder f)
        {
            f ??= SelectedFolder; if (f == null || PickGame == null) return;
            var exe = PickGame();
            if (string.IsNullOrEmpty(exe)) return;
            f.GameExe = exe;
            var icon = Core.GameNames.SaveIcon(exe);
            f.GameIcon = null; f.GameIcon = icon;
            // a folder still called "New game" takes the game's name
            if (System.Text.RegularExpressions.Regex.IsMatch(f.Name ?? "", @"(?i)^\s*(New (game|folder)( \d+| \(\d+\))?)?\s*$"))
            {
                var name = Core.GameNames.Guess(exe);
                if (!string.IsNullOrWhiteSpace(name)) f.Name = name;
            }
            CheckGames();
            Toast($"Linked to {exe}.exe. This folder lights up while it's running.");
        }

        [RelayCommand]
        private void UnlinkGame(NoteFolder f)
        {
            f ??= SelectedFolder; if (f == null) return;
            f.GameExe = null; f.GameIcon = null; f.IsGameRunning = false;
        }

        // ---------- sharing ----------

        [RelayCommand]
        private void ExportFolders(NoteFolder only)
        {
            var list = only != null ? new System.Collections.Generic.List<NoteFolder> { only } : Data.Folders.ToList();
            if (list.Count == 0) { Toast("Nothing to export yet."); return; }
            if (only == null && PickFolders != null)
            {
                list = PickFolders(list);
                if (list == null || list.Count == 0) return;
            }
            SaveIfChanged();
            var name = list.Count == 1 ? list[0].Name : "Tempo notes";
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Tempo notes (*.tempo-notes)|*.tempo-notes", FileName = name + ".tempo-notes", Title = "Export notes" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                NotesStore.Export(dlg.FileName, list);
                Toast($"Exported {list.Count} folder{(list.Count == 1 ? "" : "s")}.");
            }
            catch (Exception ex) { Toast("Export failed: " + ex.Message); }
        }

        [RelayCommand]
        private void ImportFolders()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Tempo notes (*.tempo-notes)|*.tempo-notes|All files|*.*", Title = "Import notes" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var list = NotesStore.Import(dlg.FileName);
                int renamed = 0;
                foreach (var f in list)
                {
                    var baseName = f.Name; int n = 2;
                    while (Data.Folders.Any(x => string.Equals(x.Name, f.Name, StringComparison.OrdinalIgnoreCase))) f.Name = $"{baseName} ({n++})";
                    if (f.Name != baseName) renamed++;
                    Data.Folders.Add(f);
                }
                OnPropertyChanged(nameof(HasFolders));
                CheckGames();
                if (list.Count > 0) { SelectedFile = null; SelectedFolder = list[0]; list[0].IsSelected = true; }
                Toast($"Imported {list.Count} folder{(list.Count == 1 ? "" : "s")}." + (renamed > 0 ? $" {renamed} renamed so names don't clash." : ""));
            }
            catch (Exception ex) { Toast("Import failed: " + ex.Message); }
        }

        public bool HasFolders => Data.Folders.Count > 0;

        public void SaveIfChanged()
        {
            try
            {
                var json = NotesStore.Serialize(Data);
                if (json == _lastSaved) return;
                NotesStore.Save(json);
                _lastSaved = json;
            }
            catch (Exception ex) { Toast("Couldn't save notes: " + ex.Message); }
        }

        partial void OnSelectedFolderChanged(NoteFolder oldValue, NoteFolder newValue)
        {
            if (oldValue != null) oldValue.IsSelected = false;
            if (newValue != null) newValue.IsSelected = SelectedFile == null;
        }

        partial void OnSelectedFileChanged(NoteFile oldValue, NoteFile newValue)
        {
            if (oldValue != null) oldValue.IsSelected = false;
            if (newValue != null)
            {
                newValue.IsSelected = true;
                var f = Data.Folders.FirstOrDefault(x => x.Files.Contains(newValue));
                if (f != null && SelectedFolder != f) SelectedFolder = f;
                if (f != null) f.IsSelected = false;
            }
            else if (SelectedFolder != null) SelectedFolder.IsSelected = true;
        }

        // ---------- folders and files ----------

        [RelayCommand]
        private void NewFolder()
        {
            var f = new NoteFolder { Name = "New game" };
            var file = new NoteFile { Name = "Build" };
            f.Files.Add(file);
            Data.Folders.Add(f);
            OnPropertyChanged(nameof(HasFolders));
            SelectedFile = null;
            SelectedFolder = f;
            SelectedFile = file;
        }

        [RelayCommand]
        private void SelectFolder(NoteFolder f)
        {
            if (f == null) return;
            if (SelectedFolder == f && SelectedFile == null) f.IsExpanded = !f.IsExpanded;
            else f.IsExpanded = true;
            SelectedFile = null;
            SelectedFolder = f;
            f.IsSelected = true;
        }

        [RelayCommand]
        private void SelectFile(NoteFile file) => SelectedFile = file;

        [RelayCommand]
        private void NewFile(NoteFolder f)
        {
            f ??= SelectedFolder; if (f == null) return;
            var file = new NoteFile { Name = "New file" };
            f.Files.Add(file);
            f.IsExpanded = true;
            SelectedFile = file;
        }

        // ---------------- pick several to delete ----------------
        [ObservableProperty] private bool _isPicking;
        public int PickedCount => Data.Folders.Count(f => f.IsPicked) + Data.Folders.Where(f => !f.IsPicked).Sum(f => f.Files.Count(x => x.IsPicked));
        public void TogglePick(object o)
        {
            if (o is NoteFolder f) { f.IsPicked = !f.IsPicked; foreach (var x in f.Files) x.IsPicked = f.IsPicked; }
            else if (o is NoteFile file)
            {
                file.IsPicked = !file.IsPicked;
                var parent = Data.Folders.FirstOrDefault(x => x.Files.Contains(file));
                if (parent != null && !file.IsPicked) parent.IsPicked = false;
            }
            OnPropertyChanged(nameof(PickedCount));
        }
        public void BeginPick(object o) { StartPicking(); TogglePick(o); }
        private void ClearPicks() { foreach (var f in Data.Folders) { f.IsPicked = false; foreach (var x in f.Files) x.IsPicked = false; } }
        [RelayCommand] private void StartPicking() { ClearPicks(); IsPicking = true; OnPropertyChanged(nameof(PickedCount)); }
        [RelayCommand] private void CancelPicking() { ClearPicks(); IsPicking = false; OnPropertyChanged(nameof(PickedCount)); }
        [RelayCommand] private void PickAll()
        {
            bool every = Data.Folders.All(f => f.IsPicked);
            foreach (var f in Data.Folders) { f.IsPicked = !every; foreach (var x in f.Files) x.IsPicked = !every; }
            OnPropertyChanged(nameof(PickedCount));
        }
        [RelayCommand] private void DeletePicked()
        {
            var folders = Data.Folders.Where(f => f.IsPicked).ToList();
            var files = Data.Folders.Where(f => !f.IsPicked).SelectMany(f => f.Files.Where(x => x.IsPicked).Select(x => (f, x))).ToList();
            int n = folders.Count + files.Count;
            if (n == 0) return;
            string what = (folders.Count, files.Count) switch
            {
                (1, 0) => $"the folder “{folders[0].Name}” and its files",
                (0, 1) => $"“{files[0].x.Name}”",
                (> 0, 0) => $"{folders.Count} folders and their files",
                (0, > 0) => $"{files.Count} files",
                _ => $"{folders.Count} folder{(folders.Count == 1 ? "" : "s")} and {files.Count} file{(files.Count == 1 ? "" : "s")}",
            };
            if (!Confirm($"Delete {what}?", "Their text, pictures and boards are removed. You can't undo this.")) return;
            foreach (var f in folders) Data.Folders.Remove(f);
            foreach (var (f, x) in files) f.Files.Remove(x);
            SelectedFile = null;
            SelectedFolder = Data.Folders.FirstOrDefault();
            if (SelectedFolder != null) SelectedFolder.IsSelected = true;
            IsPicking = false;
            ClearPicks();
            OnPropertyChanged(nameof(PickedCount));
            OnPropertyChanged(nameof(HasFolders));
        }

        [RelayCommand]
        private void DeleteFolder(NoteFolder f)
        {
            f ??= SelectedFolder; if (f == null) return;
            if (!Confirm($"Delete “{f.Name}”?", $"This deletes the folder and its {f.Files.Count} file{(f.Files.Count == 1 ? "" : "s")}. You can't undo this.")) return;
            int i = Data.Folders.IndexOf(f);
            Data.Folders.Remove(f);
            SelectedFile = null;
            SelectedFolder = Data.Folders.Count == 0 ? null : Data.Folders[Math.Clamp(i, 0, Data.Folders.Count - 1)];
            OnPropertyChanged(nameof(HasFolders));
        }

        [RelayCommand]
        private void DeleteFile(NoteFile file)
        {
            file ??= SelectedFile; if (file == null) return;
            if (!Confirm($"Delete “{file.Name}”?", "Its text, pictures and boards are removed. You can't undo this.")) return;
            var f = Data.Folders.FirstOrDefault(x => x.Files.Contains(file));
            f?.Files.Remove(file);
            if (SelectedFile == file) SelectedFile = null;
            if (f != null) { SelectedFolder = f; f.IsSelected = true; }
        }

        // ---------- entries in a file ----------

        [RelayCommand]
        private void AddItem(string kind)
        {
            var file = SelectedFile; if (file == null) return;
            var k = Enum.Parse<NoteKind>(kind);
            var item = new NoteItem
            {
                Kind = k,
                Title = k switch { NoteKind.Text => "Notes", NoteKind.Image => "Screenshot", _ => "Build board" }
            };
            if (k == NoteKind.Image && Clipboard.ContainsImage())
            {
                var img = TryClipboardImage();
                if (img != null) item.Image = NotesStore.SaveImage(img);
            }
            file.Items.Add(item);
        }

        [RelayCommand]
        private void RemoveItem(NoteItem item)
        {
            if (item == null || SelectedFile == null) return;
            bool hasContent = !string.IsNullOrWhiteSpace(item.Text) || item.Image != null || item.Blocks.Count > 0;
            if (hasContent && !Confirm($"Delete “{item.Title}”?", "You can't undo this.")) return;
            SelectedFile.Items.Remove(item);
        }

        [RelayCommand]
        private void MoveItemUp(NoteItem item)
        {
            var list = SelectedFile?.Items; if (list == null) return;
            int i = list.IndexOf(item); if (i > 0) list.Move(i, i - 1);
        }

        [RelayCommand]
        private void MoveItemDown(NoteItem item)
        {
            var list = SelectedFile?.Items; if (list == null) return;
            int i = list.IndexOf(item); if (i >= 0 && i < list.Count - 1) list.Move(i, i + 1);
        }

        [RelayCommand]
        private void PasteImage(NoteItem item)
        {
            if (item == null) return;
            var img = TryClipboardImage();
            if (img == null) { Toast("No picture on the clipboard. Take a screenshot (Win+Shift+S) first."); return; }
            item.Image = NotesStore.SaveImage(img);
        }

        [RelayCommand]
        private void ChooseImage(NoteItem item)
        {
            if (item == null) return;
            var name = PickImageFile();
            if (name != null) item.Image = name;
        }

        public static BitmapSource TryClipboardImage()
        {
            try
            {
                if (Clipboard.ContainsImage()) return Solid(Clipboard.GetImage());
                if (Clipboard.ContainsFileDropList())
                {
                    foreach (string p in Clipboard.GetFileDropList())
                        if (IsImageFile(p)) return new BitmapImage(new Uri(p));
                }
            }
            catch { }
            return null;
        }

        // Some screenshot tools copy pictures whose every pixel is marked see-through. Show those as solid.
        private static BitmapSource Solid(BitmapSource img)
        {
            if (img == null || img.Format != PixelFormats.Bgra32) return img;
            int stride = img.PixelWidth * 4;
            var px = new byte[stride * img.PixelHeight];
            img.CopyPixels(px, stride, 0);
            for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) return img;
            return new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0);
        }

        public static bool IsImageFile(string p)
        {
            var e = System.IO.Path.GetExtension(p ?? "").ToLowerInvariant();
            return e is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp";
        }

        public static string PickImageFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp", Title = "Choose a picture" };
            if (dlg.ShowDialog() != true) return null;
            try { return NotesStore.ImportImage(dlg.FileName); } catch { return null; }
        }
    }
}
