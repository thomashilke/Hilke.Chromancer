using System;
using System.IO;
using Hilke.Chromancer.Assets;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

public class TextAssetImporterTests : IDisposable
{
    private readonly string _tempDir = Directory
        .CreateTempSubdirectory("assets-text-importer-")
        .FullName;

    [Fact]
    public void Import_ReadsFileContentVerbatim()
    {
        var path = Path.Combine(_tempDir, "note.txt");
        File.WriteAllText(path, "hello, spectral renderer");

        var content = new TextAssetImporter().Import(path);

        Assert.Equal("hello, spectral renderer", content);
    }

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);
}
