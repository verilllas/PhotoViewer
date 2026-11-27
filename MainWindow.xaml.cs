using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PhotoViewer;

public sealed partial class MainWindow : Window
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".heic", ".avif", ".jxr", ".ico"
    };

    private List<PhotoItem> _photos = new();
    private readonly DispatcherTimer _slideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private int _index = -1;
    private bool _dragging;
    private Point _lastPoint;

    public MainWindow()
    {
        InitializeComponent();

        Title = "Фотоальбом";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 820));

        _slideTimer.Tick += (_, _) => Step(1);
    }

    private bool InViewer => ViewerLayer.Visibility == Visibility.Visible;
    private bool IsFullscreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    // ───────────────────────── Загрузка ─────────────────────────

    public async Task OpenPathAsync(string path)
    {
        if (Directory.Exists(path))
            await LoadFolderAsync(path);
        else if (File.Exists(path) && Path.GetDirectoryName(path) is { } dir)
            await LoadFolderAsync(dir, path);
    }

    private async Task LoadFolderAsync(string folder, string? select = null)
    {
        List<string> files;
        try
        {
            files = await Task.Run(() => Directory.EnumerateFiles(folder)
                .Where(f => Extensions.Contains(Path.GetExtension(f)))
                .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)
                .ToList());
        }
        catch
        {
            files = new List<string>();
        }

        _photos = files.Select(f => new PhotoItem(f)).ToList();
        Gallery.ItemsSource = _photos;

        FolderText.Text = folder;
        CountText.Text = $"{_photos.Count} фото";
        EmptyTitle.Text = "В этой папке нет изображений";
        EmptyState.Visibility = _photos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (select is not null)
        {
            var idx = _photos.FindIndex(p => string.Equals(p.Path, select, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) OpenViewer(idx);
        }
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e) => await PickFolderAsync();

    private async Task PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null) await LoadFolderAsync(folder.Path);
    }

    // ───────────────────────── Drag & Drop ─────────────────────────

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Открыть";
        }
    }

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            switch (items.FirstOrDefault())
            {
                case StorageFolder f:
                    await LoadFolderAsync(f.Path);
                    break;
                case StorageFile file when Path.GetDirectoryName(file.Path) is { } dir:
                    await LoadFolderAsync(dir, file.Path);
                    break;
            }
        }
        finally { deferral.Complete(); }
    }

    // ───────────────────────── Галерея ─────────────────────────

    private void Gallery_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PhotoItem item)
            OpenViewer(_photos.IndexOf(item));
    }

    private void SizeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (Gallery?.ItemsPanelRoot is ItemsWrapGrid grid)
        {
            grid.ItemWidth = e.NewValue;
            grid.ItemHeight = e.NewValue * 0.8;
        }
    }

    // ───────────────────────── Просмотр ─────────────────────────

    private void OpenViewer(int index)
    {
        if (index < 0 || index >= _photos.Count) return;
        ViewerLayer.Visibility = Visibility.Visible;
        SetTitleBar(ViewerTopBar);
        ShowImage(index);
    }

    private void CloseViewer()
    {
        StopSlideshow();
        if (IsFullscreen) ToggleFullscreen();
        ViewerLayer.Visibility = Visibility.Collapsed;
        SetTitleBar(AppTitleBar);
        Photo.Source = null;
        if (_index >= 0 && _index < _photos.Count)
            Gallery.ScrollIntoView(_photos[_index]);
    }

    private void ShowImage(int index)
    {
        _index = index;
        var item = _photos[index];

        var bitmap = new BitmapImage();
        bitmap.ImageOpened += (_, _) =>
        {
            if (_index == index)
                PhotoInfo.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight}  ·  {FormatSize(item.Size)}";
        };
        bitmap.UriSource = new Uri(item.Path);

        Photo.Source = bitmap;
        PhotoName.Text = item.Name;
        PhotoInfo.Text = FormatSize(item.Size);
        CounterText.Text = $"{index + 1} / {_photos.Count}";
        Scroller.ChangeView(0, 0, 1, true);
    }

    private void Step(int delta)
    {
        if (_photos.Count == 0) return;
        ShowImage((_index + delta + _photos.Count) % _photos.Count);
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1_048_576 => $"{bytes / 1_048_576.0:0.0} МБ",
        >= 1024 => $"{bytes / 1024.0:0} КБ",
        _ => $"{bytes} Б"
    };

    // ───────────────────────── Масштаб и перетаскивание ─────────────────────────

    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Масштаб 100% = «вписать в окно»
        Photo.Width = Scroller.ActualWidth;
        Photo.Height = Scroller.ActualHeight;
    }

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
        => ZoomText.Text = $"{Scroller.ZoomFactor * 100:0}%";

    private void ZoomAt(double factor, Point? anchor = null)
    {
        double z = Scroller.ZoomFactor;
        double nz = Math.Clamp(z * factor, 1, 8);
        var p = anchor ?? new Point(Scroller.ViewportWidth / 2, Scroller.ViewportHeight / 2);
        double h = (p.X + Scroller.HorizontalOffset) / z * nz - p.X;
        double v = (p.Y + Scroller.VerticalOffset) / z * nz - p.Y;
        Scroller.ChangeView(h, v, (float)nz, true);
    }

    private void Scroller_Wheel(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(Scroller);
        ZoomAt(pt.Properties.MouseWheelDelta > 0 ? 1.15 : 1 / 1.15, pt.Position);
        e.Handled = true;
    }

    private void Photo_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (Scroller.ZoomFactor > 1.05)
            Scroller.ChangeView(0, 0, 1);
        else
            ZoomAt(2.5, e.GetPosition(Scroller));
    }

    private void Photo_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Scroller.ZoomFactor > 1.001 && e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            _dragging = true;
            _lastPoint = e.GetCurrentPoint(Scroller).Position;
            Photo.CapturePointer(e.Pointer);
        }
    }

    private void Photo_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        var p = e.GetCurrentPoint(Scroller).Position;
        Scroller.ChangeView(
            Scroller.HorizontalOffset - (p.X - _lastPoint.X),
            Scroller.VerticalOffset - (p.Y - _lastPoint.Y),
            null, true);
        _lastPoint = p;
    }

    private void Photo_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Photo.ReleasePointerCaptures();
    }

    // ───────────────────────── Кнопки панели ─────────────────────────

    private void Back_Click(object sender, RoutedEventArgs e) => CloseViewer();
    private void Prev_Click(object sender, RoutedEventArgs e) => Step(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Step(1);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomAt(1.3);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomAt(1 / 1.3);
    private void Fit_Click(object sender, RoutedEventArgs e) => Scroller.ChangeView(0, 0, 1);
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void Slideshow_Click(object sender, RoutedEventArgs e) => ToggleSlideshow();

    private void ToggleFullscreen()
    {
        if (IsFullscreen)
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Default);
            FullscreenIcon.Glyph = "\uE740";
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            FullscreenIcon.Glyph = "\uE73F";
        }
    }

    private void ToggleSlideshow()
    {
        if (_slideTimer.IsEnabled) StopSlideshow();
        else { _slideTimer.Start(); SlideIcon.Glyph = "\uE769"; }
    }

    private void StopSlideshow()
    {
        _slideTimer.Stop();
        SlideIcon.Glyph = "\uE768";
    }

    // ───────────────────────── Горячие клавиши ─────────────────────────

    private void Prev_Invoked(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (!InViewer) return;
        Step(-1); a.Handled = true;
    }

    private void Next_Invoked(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (!InViewer) return;
        Step(1); a.Handled = true;
    }

    private void Escape_Invoked(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (!InViewer) return;
        if (IsFullscreen) ToggleFullscreen(); else CloseViewer();
        a.Handled = true;
    }

    private void Fullscreen_Invoked(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        ToggleFullscreen(); a.Handled = true;
    }

    private void Slideshow_Invoked(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        if (!InViewer) return;
        ToggleSlideshow(); a.Handled = true;
    }

    private async void OpenFolder_Invoked(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a)
    {
        a.Handled = true;
        await PickFolderAsync();
    }
}
