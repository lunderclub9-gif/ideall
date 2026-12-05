namespace Ideal.Security;

/// <summary>
/// Best-effort restriction of secret files. On Windows the ACL is inherited from
/// <c>%ProgramData%\IDEAL</c> (service account + Administrators only), which the MSI
/// creates; on Linux (CI) an explicit 0600 mode is applied.
/// </summary>
public static class SecureFile
{
    public static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows()) return;

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
