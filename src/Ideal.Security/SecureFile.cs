using System.Security.AccessControl;
using System.Security.Principal;

namespace Ideal.Security;

/// <summary>
/// Best-effort restriction of secret files. On Windows the ACL is inherited from
/// <c>%ProgramData%\\IDEAL</c> (service account + Administrators only), which the MSI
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

    /// <summary>
    /// Scopes <paramref name="path"/> so the installing user (identified by
    /// <paramref name="ownerSid"/>) can read it in addition to the service account.
    /// On Windows this adds an ACE for the SID; on Linux/CI the file is already
    /// 0600 to the service user, which is the CI stand-in for the owner.
    /// </summary>
    public static void RestrictPermissionsToOwner(string path, string ownerSid)
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            var info = new FileInfo(path);
            var security = info.GetAccessControl();
            var sid = new SecurityIdentifier(ownerSid);
            var rule = new FileSystemAccessRule(
                sid,
                FileSystemRights.Read,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow);
            security.AddAccessRule(rule);
            info.SetAccessControl(security);
        }
        catch (Exception)
        {
            // Best effort: never fail setup because of ACL tooling.
        }
    }
}