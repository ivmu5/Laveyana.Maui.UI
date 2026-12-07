using Laveyana.Maui.UI.Input;
using Laveyana.Maui.UI.Windows.Input;
using NUnit.Framework;

namespace Laveyana.Maui.UI.Core.Tests;

public sealed class WindowsMouseMessageDecoderTests
{
    [TestCase(0x020Cu, 0x00010008u, 0u, UiInputGesture.MouseBack)]
    [TestCase(0x020Cu, 0x00020001u, 0u, UiInputGesture.MouseForward)]
    [TestCase(0x00ACu, 0x00010002u, 0u, UiInputGesture.MouseBack)]
    [TestCase(0x00ACu, 0x00020002u, 0u, UiInputGesture.MouseForward)]
    [TestCase(0x0319u, 0u, 0x80010000u, UiInputGesture.MouseBack)]
    [TestCase(0x0319u, 0u, 0x10020004u, UiInputGesture.MouseForward)]
    public void RecognizesReleaseAndBrowserCommands(uint message, uint wParam, uint lParam, UiInputGesture expected)
    {
        Assert.That(UiWindowsMouseMessageDecoder.Decode(message, (nuint)wParam, unchecked((nint)(int)lParam)),
            Is.EqualTo(expected));
    }

    [TestCase(0x020Bu, 0x00010000u, 0u)]
    [TestCase(0x020Cu, 0x00030000u, 0u)]
    [TestCase(0x0319u, 0u, 0x80090000u)]
    [TestCase(0x0082u, 0x00010000u, 0x80010000u)]
    public void IgnoresDownUnknownAndUnrelatedMessages(uint message, uint wParam, uint lParam)
    {
        Assert.That(UiWindowsMouseMessageDecoder.Decode(message, (nuint)wParam, unchecked((nint)(int)lParam)),
            Is.Null);
    }
}
