namespace Ideal.Contracts;

/// <summary>
/// Wire protocol identity. Both ends negotiate this on every session.
/// Major mismatch = refuse; minor mismatch = operate in compatibility mode (spec v2 §5.8).
/// </summary>
public static class Protocol
{
    public const int Major = 1;
    public const int Minor = 0;

    public const string Version = "1.0";
    public const string MinClientVersion = "1.0";
    public const string PipeName = "ideal-server-v1";
    public const int DefaultHttpsPort = 8443;

    public const int MaxChangeBatch = 500;
    public const int MaxPushBatch = 200;

    public static bool IsCompatible(string? clientVersion)
    {
        if (string.IsNullOrWhiteSpace(clientVersion)) return false;
        var parts = clientVersion.Split('.');
        return parts.Length >= 1 && int.TryParse(parts[0], out var major) && major == Major;
    }
}

/// <summary>Stable diagnostic codes; the UI maps them to French strings.</summary>
public static class ErrorCodes
{
    public const string Unauthorized = "E-AUTH-0001";
    public const string ProtocolMismatch = "E-SYNC-0001";
    public const string Conflict = "E-SYNC-0042";
    public const string NotFound = "E-DATA-0004";
    public const string Validation = "E-DATA-0002";
    public const string BackupFailed = "E-BKP-0001";
    public const string RestoreFailed = "E-BKP-0002";
    public const string SetupRequired = "E-SETUP-0001";
    public const string SetupAlreadyDone = "E-SETUP-0002";
    public const string SetupPending = "E-SETUP-0003";
    public const string SetupRejected = "E-SETUP-0004";
    public const string SetupExpired = "E-SETUP-0005";
    public const string PairingRejected = "E-PAIR-0001";
    public const string PairingExpired = "E-PAIR-0002";
    public const string PairingLockedOut = "E-PAIR-0003";
    public const string Internal = "E-SRV-0500";
}
