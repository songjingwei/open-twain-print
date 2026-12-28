using OpenTwainPrint.Agent;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class OtpOptionsTests
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("yes", true)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("no", false)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void EnvFlag_ParsesValues(string? value, bool? expected)
    {
        var previous = Environment.GetEnvironmentVariable("OTP_MOCK");
        try
        {
            Environment.SetEnvironmentVariable("OTP_MOCK", value);
            Assert.Equal(expected, OtpOptions.EnvFlag("OTP_MOCK"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTP_MOCK", previous);
        }
    }

    [Fact]
    public void IncludeMockDevices_DefaultsOffInProduction()
    {
        var previousMock = Environment.GetEnvironmentVariable("OTP_MOCK");
        var previousAsp = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var previousDotnet = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        try
        {
            Environment.SetEnvironmentVariable("OTP_MOCK", null);
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production");
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Production");
            Assert.False(new OtpOptions().IncludeMockDevices);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTP_MOCK", previousMock);
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", previousAsp);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", previousDotnet);
        }
    }

    [Fact]
    public void IncludeMockDevices_OnInDevelopmentUnlessOptedOut()
    {
        var previousMock = Environment.GetEnvironmentVariable("OTP_MOCK");
        var previousAsp = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var previousDotnet = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("OTP_MOCK", null);
            Assert.True(new OtpOptions().IncludeMockDevices);

            Environment.SetEnvironmentVariable("OTP_MOCK", "0");
            Assert.False(new OtpOptions().IncludeMockDevices);

            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production");
            Environment.SetEnvironmentVariable("OTP_MOCK", "1");
            Assert.True(new OtpOptions().IncludeMockDevices);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTP_MOCK", previousMock);
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", previousAsp);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", previousDotnet);
        }
    }
}
