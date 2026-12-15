using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CinnatiWorkout.Skinfold;
using Xunit;

namespace CinnatiWorkout.Tests;

/// <summary>Ottimizzazioni per tenere l'app leggera: controlli economici prima di quelli pesanti, logo ridotto e in cache.</summary>
public sealed class LightweightTests : IDisposable
{
    readonly List<string> _files = [];

    string TempFile(string extension)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cinnati_light_{Guid.NewGuid():N}{extension}");
        _files.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var file in _files) File.Delete(file);
    }

    [Theory]
    [InlineData(Templates.SkinfoldMale)]
    [InlineData(Templates.SkinfoldFemale)]
    public void Intact_skinfold_file_does_not_offer_restore(string template)
    {
        var path = TempFile(".xlsx");
        Templates.CopyTo(template, path);
        using var workbook = SkinfoldWorkbook.Load(path);
        Assert.False(workbook.CanRestoreLayout);
    }

    [Fact]
    public void Skinfold_file_that_lost_shape_groups_offers_restore()
    {
        var path = TempFile(".xlsx");
        Templates.CopyTo(Templates.SkinfoldMale, path);
        // Come i file rovinati dalle versioni 1.0/1.1: un gruppo di forme in meno nel disegno.
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = zip.Entries.First(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.OrdinalIgnoreCase)
                                              && ReadAll(e).Contains("<xdr:grpSp>"));
            var xml = ReadAll(entry);
            int at = xml.IndexOf("<xdr:grpSp>", StringComparison.Ordinal);
            xml = xml[..at] + "<xdr:grpSp >" + xml[(at + "<xdr:grpSp>".Length)..];
            var name = entry.FullName;
            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(xml);
        }

        using var workbook = SkinfoldWorkbook.Load(path);
        Assert.True(workbook.CanRestoreLayout);
    }

    static string ReadAll(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void Large_logo_is_shrunk_and_loaded_once()
    {
        var path = TempFile(".png");
        SavePng(path, 3000, 1500);
        var settings = new AppSettings { LogoPath = path };

        var logo = settings.LoadLogo()!;
        Assert.Equal(AppSettings.LogoMaxPixels, logo.PixelWidth);
        Assert.Equal(AppSettings.LogoMaxPixels / 2, logo.PixelHeight);
        Assert.Same(logo, settings.LoadLogo());
    }

    [Fact]
    public void Small_logo_keeps_its_size()
    {
        var path = TempFile(".png");
        SavePng(path, 300, 400);
        var logo = new AppSettings { LogoPath = path }.LoadLogo()!;
        Assert.Equal(300, logo.PixelWidth);
        Assert.Equal(400, logo.PixelHeight);
    }

    [Fact]
    public void Tall_logo_is_shrunk_on_its_height()
    {
        var path = TempFile(".png");
        SavePng(path, 600, 2400);
        var logo = new AppSettings { LogoPath = path }.LoadLogo()!;
        Assert.Equal(AppSettings.LogoMaxPixels, logo.PixelHeight);
        Assert.Equal(AppSettings.LogoMaxPixels / 4, logo.PixelWidth);
    }

    static void SavePng(string path, int width, int height)
    {
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, new byte[width * height * 4], width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
