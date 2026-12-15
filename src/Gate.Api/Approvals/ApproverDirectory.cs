using System.Security.Cryptography;
using System.Text;
using Gate.Approvals;
using Gate.Policies;

namespace Gate.Api.Approvals;

/// <summary>
/// The people who may decide approval tasks. Demo users come from settings; their passwords come
/// from the environment (.env), never from the repository.
/// </summary>
public sealed class ApproverDirectory
{
    public const int MinPasswordLength = 12;

    private readonly Dictionary<string, Entry> _users;

    // Compared when the user name is unknown, so a wrong name takes as long as a wrong password.
    private readonly byte[] _dummyHash = SHA256.HashData(RandomNumberGenerator.GetBytes(32));

    public ApproverDirectory(IEnumerable<ApproverAccount> accounts, ApprovalSettings approval)
    {
        _users = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var account in accounts)
        {
            if (!approval.Roles.Contains(account.Role))
            {
                throw new InvalidOperationException(
                    $"Approver '{account.UserName}' has the role '{account.Role}', which the policy does not know.");
            }

            if (account.Password.Length < MinPasswordLength)
            {
                throw new InvalidOperationException(
                    $"The password of approver '{account.UserName}' must have at least {MinPasswordLength} characters.");
            }

            if (!_users.TryAdd(account.UserName, new Entry(account.Role, account.DisplayName, Hash(account.Password))))
            {
                throw new InvalidOperationException($"Approver '{account.UserName}' is listed twice.");
            }
        }

        if (_users.Count == 0)
        {
            throw new InvalidOperationException("No approvers are configured. See Approvers:Users in appsettings.json.");
        }
    }

    /// <summary>The approver, if the user name and password match. Otherwise null.</summary>
    public Approver? Verify(string userName, string password)
    {
        var known = _users.TryGetValue(userName, out var entry);
        var matches = CryptographicOperations.FixedTimeEquals(Hash(password), known ? entry!.PasswordHash : _dummyHash);
        return known && matches ? new Approver(userName, entry!.Role) : null;
    }

    /// <summary>
    /// The approver's current role. The cookie only names the user: a role changed in the settings
    /// applies at once, and a removed user can no longer decide anything.
    /// </summary>
    public Approver? Find(string? userName) =>
        userName is not null && _users.TryGetValue(userName, out var entry) ? new Approver(userName, entry.Role) : null;

    public string DisplayName(string userName) =>
        _users.TryGetValue(userName, out var entry) ? entry.DisplayName : userName;

    // Demo passwords are random and long, so a fast hash is enough here. Real users need a real
    // identity provider (single sign-on); this list is only for the demo.
    private static byte[] Hash(string password) => SHA256.HashData(Encoding.UTF8.GetBytes(password));

    private sealed record Entry(string Role, string DisplayName, byte[] PasswordHash);
}

public sealed record ApproverAccount(string UserName, string DisplayName, string Role, string Password);
