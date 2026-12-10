namespace LogicPOS.Application.Features.System.Licensing;

public enum LicenseStatus
{
    Unlicensed = 0,
    Licensed = 1,
    Blocked = 2
}

public static class LicenseVersions
{
    public const string Unlicensed= "LOGICPOS_UNLICENSED";
    public const string Blocked = "LOGICPOS_BLOCK";
    public const string Licensed = "LOGICPOS_LICENSED";

    // The licence "version" is the edition code issued by the licensing server;
    // every LOGICPOS_* edition except the two above is a licensed edition.
    public const string EditionPrefix = "LOGICPOS_";
}

public static class LicenseStatusHelper
{
    public static LicenseStatus FromString(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return LicenseStatus.Unlicensed;

        var code = status.Trim();
        if (string.Equals(code, LicenseVersions.Blocked, StringComparison.OrdinalIgnoreCase))
            return LicenseStatus.Blocked;
        if (string.Equals(code, LicenseVersions.Unlicensed, StringComparison.OrdinalIgnoreCase))
            return LicenseStatus.Unlicensed;

        return code.Length > LicenseVersions.EditionPrefix.Length
            && code.StartsWith(LicenseVersions.EditionPrefix, StringComparison.OrdinalIgnoreCase)
            ? LicenseStatus.Licensed
            : LicenseStatus.Unlicensed;
    }
}
