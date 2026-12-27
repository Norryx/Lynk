using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lynk.PC.Core;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Preview pictures of all games: Steam's own header, the box art the Epic launcher keeps, and for everything else the icon
/// inside the game's program. All of it is already on this PC; nothing is downloaded.
/// </summary>
public sealed class GameArtwork(GameScanners.SteamGameFiles steam, GameScanners.EpicScanner epic) : IGameArtwork
{
    /// <summary>The size of Steam's header, which the devices' tiles are made for.</summary>
    public const int Width = 460, Height = 215;

    private const int MaxSourceBytes = 8_000_000;
    private const int IconSize = 128;

    // By file and its time, so a replaced picture is made again. Null: the file has nothing to show.
    private readonly ConcurrentDictionary<(string Path, DateTime Written), GameArtworkFile?> _made = new();

    public bool Has(GameEntry game) => steam.Has(game) || Made(game) is not null;

    public GameArtworkFile? Load(GameEntry game) => steam.Load(game) ?? Made(game);

    private GameArtworkFile? Made(GameEntry game)
    {
        if (game.Source == "steam") return null;
        if (game.Kind == GameKind.Desktop) return DesktopPicture.Value;
        if (game is { Source: GameEntry.BuiltInSource, ExternalId: GameEntry.BigPictureId })
            return steam.Program is { } client ? Cached(client, FromIcon) : null;
        var app = game.Source == "epic" ? game.ExternalId : null;
        if (app is not null && epic.Picture(app) is { } picture && Cached(picture, FromPicture) is { } art) return art;
        var program = app is not null ? epic.Program(app) : game.Kind == GameKind.Executable ? game.Target : null;
        return program?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ? Cached(program, FromIcon) : null;
    }

    private GameArtworkFile? Cached(string path, Func<string, BitmapSource?> read)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return _made.GetOrAdd((path, File.GetLastWriteTimeUtc(path)), _ => Make(path, read));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static GameArtworkFile? Make(string path, Func<string, BitmapSource?> read)
    {
        try
        {
            return read(path) is { } image ? Encode(image) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or OverflowException or COMException or InvalidOperationException)
        {
            // A damaged picture only means the tile shows the game's first letter.
            return null;
        }
    }

    /// <summary>Box art stands upright and the tile is wide, so the whole box is shown over an enlarged, darkened copy of itself.</summary>
    private static BitmapSource? FromPicture(string path)
    {
        if (new FileInfo(path).Length is 0 or > MaxSourceBytes) return null;
        var image = new BitmapImage();
        using (var stream = File.OpenRead(path))
        {
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
        }
        image.Freeze();
        var wide = image.PixelWidth >= image.PixelHeight * 1.5;
        return Draw(tile =>
        {
            tile.DrawImage(image, Scaled(image, Math.Max));
            if (wide) return;
            tile.DrawRectangle(new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)), null, new Rect(0, 0, Width, Height));
            tile.DrawImage(image, Scaled(image, Math.Min));
        });
    }

    /// <summary>A plain drawing of a monitor; no file on the PC stands for its desktop.</summary>
    private static readonly Lazy<GameArtworkFile?> DesktopPicture = new(() => Encode(Draw(tile =>
    {
        tile.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)), null, new Rect(0, 0, Width, Height));
        var line = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
        tile.DrawRoundedRectangle(null, new Pen(line, 8), new Rect(Width / 2 - 72, 42, 144, 92), 10, 10);
        tile.DrawRectangle(line, null, new Rect(Width / 2 - 5, 138, 10, 24));
        tile.DrawRoundedRectangle(line, null, new Rect(Width / 2 - 38, 160, 76, 9), 4, 4);
    })));

    private static BitmapSource? FromIcon(string path)
    {
        var icons = new IntPtr[1];
        if (PrivateExtractIcons(path, 0, 256, 256, icons, null, 1, 0) is 0 or uint.MaxValue || icons[0] == IntPtr.Zero) return null;
        try
        {
            var icon = Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            icon.Freeze();
            return Draw(tile =>
            {
                tile.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)), null, new Rect(0, 0, Width, Height));
                tile.DrawImage(icon, new Rect((Width - IconSize) / 2.0, (Height - IconSize) / 2.0, IconSize, IconSize));
            });
        }
        finally { DestroyIcon(icons[0]); }
    }

    /// <summary>The picture centred over the tile: covering it with <c>Math.Max</c>, fitting inside with <c>Math.Min</c>.</summary>
    private static Rect Scaled(BitmapSource image, Func<double, double, double> pick)
    {
        var scale = pick((double)Width / image.PixelWidth, (double)Height / image.PixelHeight);
        double w = image.PixelWidth * scale, h = image.PixelHeight * scale;
        return new Rect((Width - w) / 2, (Height - h) / 2, w, h);
    }

    private static BitmapSource Draw(Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen())
        {
            context.PushClip(new RectangleGeometry(new Rect(0, 0, Width, Height)));
            draw(context);
        }
        var target = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    private static GameArtworkFile Encode(BitmapSource image)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new GameArtworkFile(stream.ToArray(), "image/jpeg");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PrivateExtractIconsW")]
    private static extern uint PrivateExtractIcons(string file, int index, int width, int height, IntPtr[] icons, uint[]? ids, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
