using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using Laveyana.Maui.UI.Images;
using Microsoft.Maui.Controls;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Tests;

[TestFixture]
public sealed class RemoteImageCacheTests
{
    private static readonly Uri Url = new("https://example.test/first.png");
    private static readonly byte[] Png =
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a0u0AAAAASUVORK5CYII=");

    [Test]
    public async Task ReusesBytesWhileReturningIndependentImageSources()
    {
        using var handler = new ImageHandler(Png);
        using var client = new HttpClient(handler);
        var cache = new UiRemoteImageCache(client, maximumEntries: 1);
        var first = await cache.TryLoadAsync(Url);
        var again = await cache.TryLoadAsync(Url);

        Assert.That(await ReadAsync(first), Is.EqualTo(Png));
        Assert.That(await ReadAsync(again), Is.EqualTo(Png));
        Assert.That(first, Is.Not.SameAs(again));
        Assert.That(handler.Requests, Is.EqualTo(1));

        await cache.TryLoadAsync(new Uri("https://example.test/second.png"));
        await cache.TryLoadAsync(Url);
        Assert.That(handler.Requests, Is.EqualTo(3));
    }

    [Test]
    public async Task ExtractsOnlyThePngFrameFromAnIcon()
    {
        var icon = new byte[22 + Png.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(icon.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(icon.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(icon.AsSpan(14), (uint)Png.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(icon.AsSpan(18), 22);
        Png.CopyTo(icon, 22);
        using var client = new HttpClient(new ImageHandler(icon));
        Assert.That(await ReadAsync(await new UiRemoteImageCache(client).TryLoadAsync(Url)), Is.EqualTo(Png));
    }

    [Test]
    public async Task RejectsExcessiveDimensionsOrEncodedBytes()
    {
        byte[] oversized = (byte[])Png.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(oversized.AsSpan(16), 2048);
        using var largeDimensions = new HttpClient(new ImageHandler(oversized));
        using var largeContent = new HttpClient(new ImageHandler(Png));
        Assert.That(await new UiRemoteImageCache(largeDimensions).TryLoadAsync(Url), Is.Null);
        Assert.That(await new UiRemoteImageCache(largeContent, maximumBytes: 34).TryLoadAsync(Url), Is.Null);
    }

    [Test]
    public async Task RejectsAnIncompletePngBeforeCreatingAnImageSource()
    {
        using var client = new HttpClient(new ImageHandler(Png[..^12]));
        Assert.That(await new UiRemoteImageCache(client).TryLoadAsync(Url), Is.Null);
    }

    [Test]
    public async Task FailedResponseIsRetriedOnTheNextRequest()
    {
        using var handler = new ImageHandler(Png) { FailFirst = true };
        using var client = new HttpClient(handler);
        var cache = new UiRemoteImageCache(client);
        Assert.That(await cache.TryLoadAsync(Url), Is.Null);
        Assert.That(await ReadAsync(await cache.TryLoadAsync(Url)), Is.EqualTo(Png));
        Assert.That(handler.Requests, Is.EqualTo(2));
    }

    private static async Task<byte[]> ReadAsync(ImageSource? source)
    {
        Assert.That(source, Is.TypeOf<StreamImageSource>());
        await using var stream = await ((StreamImageSource)source!).Stream(CancellationToken.None);
        using var output = new MemoryStream();
        await stream.CopyToAsync(output);
        return output.ToArray();
    }

    private sealed class ImageHandler(byte[] content) : HttpMessageHandler
    {
        internal int Requests { get; private set; }
        internal bool FailFirst { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var status = FailFirst && Requests == 1 ? HttpStatusCode.NotFound : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(content) });
        }
    }
}
