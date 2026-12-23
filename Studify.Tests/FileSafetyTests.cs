using Studify.Services;

namespace Studify.Tests;

public class FileSafetyTests
{
    [Theory]
    [InlineData("photo.JPG", "image/jpeg")]
    [InlineData("photo.jpeg", "image/jpeg")]
    [InlineData("video.MP4", "video/mp4")]
    [InlineData("video.webm", "video/webm")]
    [InlineData("document.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("archive.zip", "application/zip")]
    [InlineData("page.html", "application/octet-stream")]
    [InlineData("script.js", "application/octet-stream")]
    [InlineData("image.svg", "application/octet-stream")]
    [InlineData("no-extension", "application/octet-stream")]
    public void ResolveContentType_UsesSafeExtensionMapping(string fileName, string expected)
    {
        Assert.Equal(expected, UploadedFileStorage.ResolveContentType(fileName));
    }

    [Theory]
    [InlineData("scheme.png", "image/png")]
    [InlineData("scheme.webp", "image/webp")]
    [InlineData("animation.gif", "image/gif")]
    [InlineData("scheme.svg", "application/octet-stream")]
    public void ResolveImageContentType_AllowsOnlyRasterFormats(string fileName, string expected)
    {
        Assert.Equal(expected, UploadedFileStorage.ResolveImageContentType(fileName));
    }

    [Theory]
    [InlineData("lesson.mp4", "video/mp4")]
    [InlineData("lesson.m4v", "video/mp4")]
    [InlineData("lesson.ogv", "video/ogg")]
    [InlineData("lesson.avi", "application/octet-stream")]
    public void ResolveVideoContentType_AllowsOnlySupportedFormats(string fileName, string expected)
    {
        Assert.Equal(expected, UploadedFileStorage.ResolveVideoContentType(fileName));
    }

    [Fact]
    public void TransferLimits_LimitArchiveEntriesAndUnpackedSize()
    {
        Assert.Equal(2L * 1024 * 1024 * 1024, TransferLimits.MaxArchiveBytes);
        Assert.Equal(8L * 1024 * 1024 * 1024, TransferLimits.MaxUncompressedBytes);
        Assert.Equal(5000, TransferLimits.MaxEntries);
        Assert.Equal(50L * 1024 * 1024, TransferLimits.MaxManifestBytes);
    }
}
