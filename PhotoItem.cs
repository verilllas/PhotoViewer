using Microsoft.UI.Xaml.Media.Imaging;

namespace PhotoViewer;

public sealed class PhotoItem
{
    private BitmapImage? _thumb;

    public PhotoItem(string path) => Path = path;

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);

    public long Size
    {
        get
        {
            try { return new FileInfo(Path).Length; }
            catch { return 0; }
        }
    }

    // Миниатюра создаётся лениво — только когда плитка реально показана на экране
    public BitmapImage Thumb => _thumb ??= new BitmapImage
    {
        DecodePixelWidth = 400,
        UriSource = new Uri(Path)
    };
}
