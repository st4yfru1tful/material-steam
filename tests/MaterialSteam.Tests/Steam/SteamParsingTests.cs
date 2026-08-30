using MaterialSteam.Models;
using MaterialSteam.Steam.Parsing;

namespace MaterialSteam.Tests.Steam;

public sealed class SteamParsingTests
{
    [Fact]
    public void LibraryFoldersParser_ParsesModernNestedFormatAndLargeIdentifiers()
    {
        using var temporary = new TemporaryDirectory();
        var secondary = temporary.GetPath("Secondary Library");
        Directory.CreateDirectory(secondary);
        var text = TestFixture.Read("modern-libraryfolders.vdf")
            .Replace("__ROOT__", TestFixture.EscapePath(temporary.DirectoryPath), StringComparison.Ordinal)
            .Replace("__SECONDARY__", TestFixture.EscapePath(secondary), StringComparison.Ordinal);

        var result = new SteamLibraryFoldersParser().Parse(text, temporary.DirectoryPath);

        Assert.Equal(2, result.Count);
        Assert.Equal([0, 2], result.Select(library => library.Index));
        Assert.Equal("5777681047222508961", result[0].ContentId);
        Assert.Equal(7_109_394_728UL, result[0].DeclaredApps[4000]);
        Assert.Equal(150_201_135_524UL, result[0].DeclaredApps[1285190]);
        Assert.Equal(4_000_000_000_000UL, result[1].ReportedTotalSizeBytes);
        Assert.True(result.All(library => library.IsAvailable));
    }

    [Fact]
    public void LibraryFoldersParser_ParsesLegacyFlatFormatAndIgnoresMetadataKeys()
    {
        using var temporary = new TemporaryDirectory();
        var secondary = temporary.GetPath("Legacy Library");
        Directory.CreateDirectory(secondary);
        var text = TestFixture.Read("legacy-libraryfolders.vdf")
            .Replace("__ROOT__", TestFixture.EscapePath(temporary.DirectoryPath), StringComparison.Ordinal)
            .Replace("__SECONDARY__", TestFixture.EscapePath(secondary), StringComparison.Ordinal);

        var result = new SteamLibraryFoldersParser().Parse(text, temporary.DirectoryPath);

        Assert.Equal(2, result.Count);
        Assert.Equal(0, result[0].Index);
        Assert.Equal(3, result[1].Index);
        Assert.Empty(result[0].DeclaredApps);
        Assert.Null(result[0].ContentId);
    }

    [Fact]
    public void AppManifestParser_ParsesStateTimestampsDepotsAndProgress()
    {
        using var temporary = new TemporaryDirectory();
        var installPath = temporary.GetPath("steamapps", "common", "GarrysMod");
        Directory.CreateDirectory(installPath);
        var manifestPath = temporary.GetPath("steamapps", "appmanifest_4000.acf");

        var result = new SteamAppManifestParser().Parse(
            TestFixture.Read("appmanifest-update-required.acf"),
            manifestPath,
            temporary.DirectoryPath);

        Assert.Equal(4000U, result.AppId);
        Assert.Equal("Garry's Mod", result.Name);
        Assert.True(result.IsFullyInstalled);
        Assert.True(result.RequiresUpdate);
        Assert.Equal(SteamInstallationStatus.UpdateRequired, result.Status);
        Assert.Equal(0.25, result.DownloadProgress);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), result.LastUpdatedAt);
        Assert.Equal("8989514576105529138", result.InstalledDepots[4001].ManifestId);
        Assert.Equal(6_800_537_492UL, result.InstalledDepots[4001].SizeBytes);
        Assert.Equal("english", result.Language);
        Assert.True(result.IsInstallDirectoryAvailable);
    }

    [Fact]
    public void AppManifestParser_RejectsInstallDirectoryTraversal()
    {
        using var temporary = new TemporaryDirectory();
        var text = TestFixture.Read("appmanifest-update-required.acf")
            .Replace("\"GarrysMod\"", "\"..\\\\private\"", StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => new SteamAppManifestParser().Parse(
            text,
            temporary.GetPath("steamapps", "appmanifest_4000.acf"),
            temporary.DirectoryPath));
    }
}
