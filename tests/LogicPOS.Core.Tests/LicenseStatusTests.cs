using LogicPOS.Application.Features.System.Licensing;
using Xunit;

namespace LogicPOS.Core.Tests;

public class LicenseStatusTests
{
    [Theory]
    [InlineData("LOGICPOS_LICENSED", LicenseStatus.Licensed)]
    [InlineData("LOGICPOS_BUSINESS", LicenseStatus.Licensed)]
    [InlineData("LOGICPOS_BLOCK", LicenseStatus.Blocked)]
    [InlineData("LOGICPOS_UNLICENSED", LicenseStatus.Unlicensed)]
    [InlineData("LOGICPOS_PROFESSIONAL", LicenseStatus.Licensed)]
    [InlineData("logicpos_enterprise", LicenseStatus.Licensed)]
    [InlineData("TIMETRACK_PROFESSIONAL", LicenseStatus.Unlicensed)]
    [InlineData("LOGICPOS_", LicenseStatus.Unlicensed)]
    [InlineData("", LicenseStatus.Unlicensed)]
    [InlineData(null, LicenseStatus.Unlicensed)]
    public void FromString_maps_edition_code_to_status(string? version, LicenseStatus expected)
    {
        Assert.Equal(expected, LicenseStatusHelper.FromString(version));
    }
}
