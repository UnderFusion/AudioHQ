using System.Runtime.InteropServices;
using AudioHQ.Cli;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public class AudioErrorMessagesTests
{
    [Theory]
    [InlineData(unchecked((int)0x8889000A), "EXCLUSIVE")]
    [InlineData(unchecked((int)0x88890008), "audio format")]
    [InlineData(unchecked((int)0x88890004), "not available")]
    [InlineData(unchecked((int)0x80070490), "no matching audio device")]
    public void DescribeHResult_ExplainsKnownCodes(int hresult, string expectedFragment)
    {
        string message = AudioErrorMessages.DescribeHResult(hresult);
        Assert.Contains(expectedFragment, message);
    }

    [Fact]
    public void DescribeHResult_KeepsTheHexForUnknownCodes()
    {
        Assert.Equal("audio device error 0x12345678", AudioErrorMessages.DescribeHResult(0x12345678));
    }

    [Fact]
    public void Describe_UsesTheMappingForComExceptions()
    {
        var ex = new COMException("raw COM text", unchecked((int)0x88890008));
        Assert.Equal(AudioErrorMessages.DescribeHResult(ex.HResult), AudioErrorMessages.Describe(ex));
    }

    [Fact]
    public void Describe_NamesTheChannelMismatch()
    {
        var ex = new ChannelCountMismatchException(2, 6, new InvalidOperationException("inner"));
        string message = AudioErrorMessages.Describe(ex);
        Assert.Contains("2", message);
        Assert.Contains("6", message);
    }

    [Fact]
    public void Describe_FallsBackToTheExceptionMessage()
    {
        var ex = new InvalidOperationException("Source device is no longer active.");
        Assert.Equal("Source device is no longer active.", AudioErrorMessages.Describe(ex));
    }

    [Fact]
    public void Describe_HandlesEmptyMessageAndNull()
    {
        Assert.Equal(
            nameof(InvalidOperationException),
            AudioErrorMessages.Describe(new InvalidOperationException(string.Empty)));
        Assert.Equal("unknown error", AudioErrorMessages.Describe(null));
    }
}
