using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DosBoxW11.App.Converters;

namespace DosBoxW11.App.Behaviors;

/// <summary>
/// Shows an image file as a Border's background, decoded on a background thread so that scrolling through
/// hundreds of covers stays smooth. Recently shown images are kept in memory.
/// Usage: <c>b:AsyncImage.Path="{Binding CoverPath}" b:AsyncImage.DecodeWidth="320"</c>.
/// </summary>
public static class AsyncImage
{
    private const int CacheSize = 250;

    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path", typeof(string), typeof(AsyncImage), new PropertyMetadata(null, OnPathChanged));

    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.RegisterAttached(
        "DecodeWidth", typeof(int), typeof(AsyncImage), new PropertyMetadata(320));

    private static readonly Dictionary<(string, int), LinkedListNode<((string, int) Key, ImageSource Image)>> Cache = new();
    private static readonly LinkedList<((string, int) Key, ImageSource Image)> Recent = new();
    private static readonly SemaphoreSlim Decoders = new(Math.Max(2, Environment.ProcessorCount / 2));

    public static string? GetPath(DependencyObject o) => (string?)o.GetValue(PathProperty);

    public static void SetPath(DependencyObject o, string? value) => o.SetValue(PathProperty, value);

    public static int GetDecodeWidth(DependencyObject o) => (int)o.GetValue(DecodeWidthProperty);

    public static void SetDecodeWidth(DependencyObject o, int value) => o.SetValue(DecodeWidthProperty, value);

    private static async void OnPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border)
        {
            return;
        }

        var path = e.NewValue as string;
        if (string.IsNullOrEmpty(path))
        {
            border.Background = null;
            return;
        }

        var key = (path, GetDecodeWidth(border));
        if (TryGet(key, out var cached))
        {
            border.Background = Brush(cached);
            return;
        }

        border.Background = null;
        var image = await Task.Run(() => Load(key.path, key.Item2));
        if (image is null || GetPath(border) != path)
        {
            return; // the card shows another game by now (recycled while scrolling)
        }

        Put(key, image);
        border.Background = Brush(image);
    }

    private static Brush Brush(ImageSource image)
    {
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }

    private static ImageSource? Load(string path, int width)
    {
        Decoders.Wait();
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var sourceWidth = PathToImageConverter.PixelWidth(stream);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 0 && (sourceWidth == 0 || sourceWidth > width))
            {
                image.DecodePixelWidth = width;
            }

            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FileFormatException)
        {
            return null;
        }
        finally
        {
            Decoders.Release();
        }
    }

    private static bool TryGet((string, int) key, out ImageSource image)
    {
        if (Cache.TryGetValue(key, out var node))
        {
            Recent.Remove(node);
            Recent.AddFirst(node);
            image = node.Value.Image;
            return true;
        }

        image = null!;
        return false;
    }

    private static void Put((string, int) key, ImageSource image)
    {
        if (Cache.ContainsKey(key))
        {
            return;
        }

        Cache[key] = Recent.AddFirst((key, image));
        while (Recent.Count > CacheSize)
        {
            Cache.Remove(Recent.Last!.Value.Key);
            Recent.RemoveLast();
        }
    }
}
