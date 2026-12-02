using System.Drawing.Printing;
using System.Net;
using System.Text;
using System.Net.Sockets;
using System.Drawing.Imaging;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Metadata;
using System.Runtime.InteropServices;
using System.Diagnostics.CodeAnalysis;
using SixLabors.ImageSharp.Drawing.Processing;
public struct Set
{
    public Distribution distribution;
    public Size resolution;
    public int dpi;
    public string[] paths;
    public Set(Distribution distribution, Size resolution, int dpi, string[] paths) : this()
    {
        this.distribution = distribution;
        this.resolution = resolution;
        this.dpi = dpi;
        this.paths = paths;
    }
    public static Result<Set, string> Load(string directory)
    {
        if (!Directory.Exists(directory))
            return "Directory does not exist";

        var files = Directory.GetFiles(directory);
        if (files.Length == 0)
            return "Directory is empty";

        var filteredFiles = files.Where(x => x.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
        || x.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
        || x.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)).ToArray();

        var svg_present = filteredFiles.Any(x => x.EndsWith(".svg", StringComparison.OrdinalIgnoreCase));
        if (filteredFiles.Length == 0)
            return "None of the files in directory are images. Supported formats 'svg|png|jpg|jpeg|bmp'";

        if (svg_present)
            return "TODO";

        var info = SixLabors.ImageSharp.Image.Identify(filteredFiles[0]);
        double dpi = info.Metadata.ResolutionUnits switch
        {
            PixelResolutionUnit.PixelsPerInch => info.Metadata.HorizontalResolution,
            PixelResolutionUnit.PixelsPerMeter => info.Metadata.HorizontalResolution * 0.0254,
            PixelResolutionUnit.PixelsPerCentimeter => info.Metadata.HorizontalResolution * 2.54,
            _ => 96
        };
        if (dpi <= 0) dpi = 96;
        return new Set(new(filteredFiles.Length), new(info.Width, info.Height), (int)dpi, filteredFiles);
    }
    public readonly Size ActualSize(int targetDpi) => new((int)double.Round(resolution.Width * (targetDpi / (double)dpi)), (int)double.Round(resolution.Height * (targetDpi / (double)dpi)));
    public readonly Size ActualSizeScaled(int targetDpi, double scale)
    {
        var result = ActualSize(targetDpi);
        result.Width = (int)double.Round(result.Width * scale);
        result.Height = (int)double.Round(result.Height * scale);
        return result;
    }
}
public struct Distribution
{
    public ulong[] Weights { get; private set; }
    public ulong TotalWeight { get; private set; }
    public Distribution(int size)
    {
        Weights = new ulong[size];
        for (int i = 0; i < size; i++)
            Weights[i] = 1;
        TotalWeight = (ulong)size;
    }
    public readonly int RollIndex(Random random)
    {
        ulong roll = (ulong)random.NextInt64((long)TotalWeight);
        int index = 0;
        for (int j = 0; j < Weights.Length; j++)
        {
            if (roll < Weights[j])
            {
                index = j;
                break;
            }
            roll -= Weights[j];
        }
        return index;
    }

}
public struct PageGenerationSettings()
{
    public (int, int, int, int) pageMargins = (0, 0, 0, 0);
    public (int, int, int, int) cardMargins = (0, 0, 0, 0);
    public Rgb24 backgroundFill = new(255, 255, 255);
    public Rgb24 cardBackgroundFill = new(255, 255, 255);
    public Rgb24 marginFill = new(255, 255, 255);
    public double scalePreDivision = 1.0;
    public double scalePostDivision = 1.0;
    public readonly static PageGenerationSettings Default = new();
}
internal class Program
{
    private const int DPI = 300;
    private const string PrinterName = "Mock Printer";
    public static ErrorProne<string> GetA4PaperSizedDocument(in PrintDocument doc, string PrinterName)
    {
        doc.PrinterSettings.PrinterName = PrinterName;

        if (!doc.PrinterSettings.IsValid)
            return $"Printer {PrinterName} not found.";

        PaperSize? a4 = null;
        foreach (PaperSize ps in doc.PrinterSettings.PaperSizes)
        {
            Console.WriteLine($"{ps.PaperName,-30} {ps.Kind,-12} {ps.Width / 100.0:F2} x {ps.Height / 100.0:F2} in " +
                              $"({ps.Width * 0.254:F0} x {ps.Height * 0.254:F0} mm)");

            if (ps.Kind == PaperKind.A4 || ps.PaperName == "A4")
            {
                a4 = ps;
                break;
            }
        }
        if (a4 == null)
            return "A4 is not supported on selected printer";
        doc.DefaultPageSettings.PaperSize = a4;
        return ErrorProne<string>.Ok();
    }
    public static ErrorProne<string> GeneratePage(in Set set, in SixLabors.ImageSharp.Image<Bgr24> canvas, PageGenerationSettings settings)
    {
        canvas.Mutate(x => x.Paint(x => x.Fill(SixLabors.ImageSharp.Drawing.Processing.Brushes.Solid(SixLabors.ImageSharp.Color.FromPixel(settings.backgroundFill)))));

        int widthPx = canvas.Width;
        int heightPx = canvas.Height;

        var actual = set.ActualSizeScaled(DPI, settings.scalePreDivision);
        int colsV = widthPx / actual.Width;
        int rowsV = heightPx / actual.Height;
        int vertical_cards = colsV * rowsV;

        int colsH = widthPx / actual.Height;
        int rowsH = heightPx / actual.Width;
        int horizontal_cards = colsH * rowsH;

        var is_vertical = vertical_cards > horizontal_cards;
        var cache = new Dictionary<int, SixLabors.ImageSharp.Image<Rgba32>>();
        if (is_vertical || true)
        {
            var use_indexes = new int[vertical_cards];
            for (int i = 0; i < use_indexes.Length; i++)
                use_indexes[i] = set.distribution.RollIndex(Random.Shared);
            var position = new SixLabors.ImageSharp.Point(0, 0);
            for (int i = 0; i < vertical_cards; i++)
            {
                SixLabors.ImageSharp.Image<Rgba32> image;
                if (!cache.TryGetValue(use_indexes[i], out var cachedImage))
                {
                    var loadedImage = SixLabors.ImageSharp.Image.Load<Rgba32>(set.paths[use_indexes[i]]);
                    loadedImage.Mutate(x => x.Resize(actual.Width, actual.Height, KnownResamplers.Lanczos3));
                    cache.Add(use_indexes[i], loadedImage);
                    image = loadedImage;
                }
                else
                    image = cachedImage;

                canvas.Mutate(x => x.Paint(x => x.Fill(SixLabors.ImageSharp.Drawing.Processing.Brushes.Solid(SixLabors.ImageSharp.Color.FromPixel(settings.cardBackgroundFill)), new SixLabors.ImageSharp.Rectangle(position, image.Size))));
                canvas.Mutate(c => c.DrawImage(image, position, 1f));

                position.X += actual.Width;
                if (position.X + actual.Width > canvas.Width)
                {
                    position.X = 0;
                    position.Y += actual.Height;
                }
            }
        }
        foreach (var image in cache)
            image.Value.Dispose();
        return ErrorProne<string>.Ok();
    }
    public static ErrorProne<string> PrintCanvas(in PrintDocument doc, in SixLabors.ImageSharp.Image<Bgr24> canvas)
    {
        int widthPx = canvas.Width;
        int heightPx = canvas.Height;

        using var bmp = new Bitmap(widthPx, heightPx, PixelFormat.Format24bppRgb);
        bmp.SetResolution(DPI, DPI);

        var bmpData = bmp.LockBits(
            new Rectangle(0, 0, widthPx, heightPx),
            ImageLockMode.WriteOnly,
            PixelFormat.Format24bppRgb);
        try
        {
            byte[] rowBuffer = new byte[widthPx * 3];
            canvas.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    MemoryMarshal.AsBytes(accessor.GetRowSpan(y)).CopyTo(rowBuffer);
                    Marshal.Copy(rowBuffer, 0, bmpData.Scan0 + y * bmpData.Stride, rowBuffer.Length);
                }
            });
        }
        finally
        {
            bmp.UnlockBits(bmpData);
        }
        doc.PrintPage += (s, e) =>
        {
            var g = e.Graphics;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;

            g.PageUnit = GraphicsUnit.Pixel;
            g.TranslateTransform(-e.PageSettings.HardMarginX / 100f * g.DpiX, -e.PageSettings.HardMarginY / 100f * g.DpiY);

            int targetW = (int)Math.Round(e.PageBounds.Width / 100.0 * g.DpiX);
            int targetH = (int)Math.Round(e.PageBounds.Height / 100.0 * g.DpiY);

            g.DrawImage(bmp, new Rectangle(0, 0, targetW, targetH),
                0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);

            e.HasMorePages = false;
        };

        Console.WriteLine("Sending print job to Windows Spooler...");
        doc.Print();

        return ErrorProne<string>.Ok();
    }
    private static void Main()
    {
        var th = new Thread(MockPrinter.Start) { IsBackground = true };
        th.Start();
        while (!MockPrinter.Ready && !MockPrinter.Error) { }

        using var doc = new PrintDocument();
        if (GetA4PaperSizedDocument(doc, PrinterName).TryGetError(out var derror))
        {
            Console.WriteLine($"Wasnt able to get a4 sized document on selected printer.\nReason:{derror}");
            return;
        }

        if (!Set.Load("./Sets/cards-png-691px").TryGetValue(out var set, out var serror))
        {
            Console.WriteLine($"Wasnt able to load set.\nReason:{serror}");
            return;
        }

        var a4Size = doc.DefaultPageSettings.PaperSize;
        int widthPx = (int)Math.Round(a4Size.Width / 100.0 * DPI);
        int heightPx = (int)Math.Round(a4Size.Height / 100.0 * DPI);
        using var canvas = new SixLabors.ImageSharp.Image<Bgr24>(widthPx, heightPx);
        if (GeneratePage(set, canvas, PageGenerationSettings.Default).TryGetError(out var cerror))
        {
            Console.WriteLine($"Wasnt able to generate canvas.\nReason:{cerror}");
            return;
        }

        if (PrintCanvas(doc, canvas).TryGetError(out var perror))
        {
            Console.WriteLine($"Wasnt able to print canvas.\nReason:{perror}");
            return;
        }

        while (MockPrinter.Ready && !MockPrinter.Error) { }
    }
}
public static class MockPrinter
{
    internal static volatile bool Ready = false;
    internal static volatile bool Error = false;
    internal static void Start()
    {
        try
        {
            using var server = new TcpListener(IPAddress.Loopback, 9091);
            server.Start();
            Console.WriteLine("Mock printer listening on 127.0.0.1:9091");
            Ready = true;

            int jobNumber = 0;
            while (true)
            {
                using var client = server.AcceptTcpClient();
                using var stream = client.GetStream();

                var path = Path.GetFullPath($"job_{++jobNumber}.pdf");
                using (var file = File.Create(path))
                {
                    stream.CopyTo(file);
                }

                long length = new FileInfo(path).Length;
                if (length == 0)
                {
                    Console.WriteLine("Ignored empty 0-byte connection (port probe).");
                    File.Delete(path);
                    jobNumber--;
                    continue;
                }

                var head = new byte[Math.Min(16, (int)length)];
                using (var f = File.OpenRead(path))
                    _ = f.Read(head, 0, head.Length);

                string ascii = Encoding.ASCII.GetString(head);
                Console.WriteLine(ascii.StartsWith("%PDF")
                    ? $"Job {jobNumber} saved ({length} bytes): {path}"
                    : $"Job {jobNumber} saved ({length} bytes) but is NOT a PDF (starts with '{ascii}'): {path}");
                Ready = false;
                break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"MockPrinter error: {ex}");
            Error = true;
            Ready = false;
        }
    }
}

/// <summary>
///  Based on:
///  https://dev.to/ephilips/better-error-handling-in-c-with-result-types-4aan
/// </summary>
/// <typeparam name="T">Return</typeparam>
/// <typeparam name="E">Error</typeparam>
public readonly struct Result<T, E>
{
    private readonly byte _state;
    private readonly T? _value;
    private readonly E? _error;

    private Result(T value) { _state = 1; _value = value; _error = default; }
    private Result(E error) { _state = 2; _value = default; _error = error; }

    public bool IsOk => _state == 1;
    public bool IsErr => _state == 2;

    public static Result<T, E> Ok(T value) => new(value);
    public static Result<T, E> Err(E error) => new(error);

    public bool TryGetValue(
        [MaybeNullWhen(false)] out T value,
        [MaybeNullWhen(true)] out E error)
    {
        if (_state == 0)
            throw new InvalidOperationException("Result is uninitialized (default).");

        value = _value!;
        error = _error!;
        return _state == 1;
    }
    public bool TryGetError([MaybeNullWhen(false)] out E error)
    {
        if (_state == 0)
            throw new InvalidOperationException("Result is uninitialized (default).");

        error = _error!;
        return _state == 2;
    }

    public R Match<R>(Func<T, R> ok, Func<E, R> err) => _state switch
    {
        1 => ok(_value!),
        2 => err(_error!),
        _ => throw new InvalidOperationException("Result is uninitialized (default).")
    };

    public static implicit operator Result<T, E>(T value) => new(value);
    public static implicit operator Result<T, E>(E error) => new(error);
}
public readonly struct ErrorProne<E>
{
    private readonly byte _state;
    private readonly E? _error;

    public ErrorProne() { _state = 1; _error = default; }
    private ErrorProne(E error) { _state = 2; _error = error; }

    public bool IsOk => _state == 1;
    public bool IsErr => _state == 2;

    public static ErrorProne<E> Ok() => new();
    public static ErrorProne<E> Err(E error) => new(error);

    public bool TryGetError([MaybeNullWhen(false)] out E error)
    {
        if (_state == 0)
            throw new InvalidOperationException("Result is uninitialized (default).");

        error = _error!;
        return _state == 2;
    }


    public static implicit operator ErrorProne<E>(E error) => new(error);
}