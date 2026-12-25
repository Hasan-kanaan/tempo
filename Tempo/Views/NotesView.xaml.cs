using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tempo.Core;

namespace Tempo.Views
{
    public partial class NotesView : UserControl
    {
        private NotesViewModel _vm;
        private NoteFile _watchedFile;

        public NotesView()
        {
            InitializeComponent();
            DataContextChanged += (s, e) => Attach(e.NewValue as NotesViewModel);
            KeyDown += OnKeyDown;
            // clicking a file on the folder page opens it
            AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
            {
                for (var d = e.OriginalSource as DependencyObject; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                    if (d is FilePreview fp && fp.DataContext is NoteFile f) { _vm?.SelectFileCommand.Execute(f); e.Handled = true; return; }
            }), true);
        }

        private void Attach(NotesViewModel vm)
        {
            if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
            _vm = vm;
            if (_vm == null) return;
            _vm.PropertyChanged += OnVmChanged;
            _vm.Confirm = (title, msg) => ConfirmDialog.Ask(Window.GetWindow(this), title, msg, "Delete");
            _vm.PickFolders = list => PickMacrosDialog.Ask(Window.GetWindow(this), "Export notes", "Pick which game folders go into the file. Pictures are included.", "Export", list, f => f.Name, f => $"{f.Files.Count} file{(f.Files.Count == 1 ? "" : "s")}");
            _vm.PickGame = () => GamePickDialog.Ask(Window.GetWindow(this));
            _vm.Data.Folders.CollectionChanged += (s, e) => UpdatePanes();
            UpdatePanes();
        }

        private void OnVmChanged(object s, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(NotesViewModel.SelectedFile) or nameof(NotesViewModel.SelectedFolder)) { CloseBoard(); UpdatePanes(); }
        }

        private void UpdatePanes()
        {
            if (_vm == null) return;
            if (_watchedFile != null) _watchedFile.Items.CollectionChanged -= OnItemsChanged;
            _watchedFile = _vm.SelectedFile;
            if (_watchedFile != null) _watchedFile.Items.CollectionChanged += OnItemsChanged;

            bool hasFile = _vm.SelectedFile != null;
            bool hasFolder = _vm.SelectedFolder != null;
            FilePane.Visibility = hasFile ? Visibility.Visible : Visibility.Collapsed;
            FolderPane.Visibility = !hasFile && hasFolder ? Visibility.Visible : Visibility.Collapsed;
            FileEmpty.Visibility = hasFile && _vm.SelectedFile.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnItemsChanged(object s, NotifyCollectionChangedEventArgs e)
        {
            UpdatePanes();
            if (e.Action == NotifyCollectionChangedAction.Add)
                Dispatcher.BeginInvoke(() => ItemsScroll.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Background);
        }

        // Ctrl+V anywhere in a file (outside a text box or board) adds the screenshot as a picture.
        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Handled || _vm?.SelectedFile == null) return;
            if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
            {
                var img = NotesViewModel.TryClipboardImage();
                if (img == null) return;
                _vm.SelectedFile.Items.Add(new NoteItem { Kind = NoteKind.Image, Title = "Screenshot", Image = NotesStore.SaveImage(img) });
                e.Handled = true;
            }
        }

        // Opens a board over the whole notes pane, or closes the open one.
        private void Board_Expand(NoteItem item)
        {
            if (item == null || BoardHost.Child != null) { CloseBoard(); return; }
            item.IsBoardOpen = true;
            var big = new BoardView { IsFull = true, DataContext = item };
            big.ExpandClicked += Board_Expand;
            BoardHost.Child = big;
            BoardHost.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(() => big.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void CloseBoard()
        {
            if (BoardHost.Child is not BoardView big) return;
            var item = big.DataContext as NoteItem;
            BoardHost.Child = null;
            BoardHost.Visibility = Visibility.Collapsed;
            big.DataContext = null;
            if (item != null) item.IsBoardOpen = false;
        }

        private void Image_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is NoteItem item && item.Image != null)
                ImageViewer.Show(Window.GetWindow(this), item.Image);
        }

        private void FolderNewFile_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is NoteFolder f) _vm.NewFileCommand.Execute(f);
        }

        private void FolderLink_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is NoteFolder f) _vm.LinkGameCommand.Execute(f);
        }

        private void FolderExport_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is NoteFolder f) _vm.ExportFoldersCommand.Execute(f);
        }

        private void FolderDelete_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is NoteFolder f) _vm.DeleteFolderCommand.Execute(f);
        }

        private void StartPick_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is NotesViewModel vm && (sender as FrameworkElement)?.DataContext is object item) vm.BeginPick(item);
        }
    }
}
