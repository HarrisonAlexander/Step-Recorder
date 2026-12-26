using System.Runtime.InteropServices;
using Xunit;

namespace StepRecorder.Tests;

public class TypedTextTests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadKeyboardLayoutW(string id, uint flags);

    [Theory]
    [InlineData(0xBA, false, ';')] [InlineData(0xBA, true, ':')]
    [InlineData(0xBD, false, '-')] [InlineData(0xBD, true, '_')]
    [InlineData(0x32, false, '2')] [InlineData(0x32, true, '@')]
    [InlineData(0x41, false, 'a')] [InlineData(0x41, true, 'A')]
    [InlineData(0x20, false, ' ')]
    public void Shifted_symbols_are_recorded_as_typed(uint vk, bool shift, char expected) =>
        Assert.Equal(expected, Recorder.TypedChar(vk, shift, LoadKeyboardLayoutW("00000409", 0x80)));
}
