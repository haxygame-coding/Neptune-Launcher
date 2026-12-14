using System.Security.Cryptography;
using System.Text;

namespace Neptune;

public sealed class AccountFile
{
    public List<Account> Accounts { get; set; } = new();
    public string? ActiveId { get; set; }
}

public sealed class AccountStore
{
    private readonly Paths _paths;

    public AccountStore(Paths paths) => _paths = paths;

    public List<Account> Accounts { get; private set; } = new();
    public string? ActiveId { get; private set; }

    public Account? Active =>
        Accounts.FirstOrDefault(account => account.Id == ActiveId) ?? Accounts.FirstOrDefault();

    public void Load()
    {
        var file = Json.Load(_paths.AccountsFile, new AccountFile());
        Accounts = file.Accounts ?? new List<Account>();
        ActiveId = file.ActiveId;
    }

    private void Save(string? activeId)
    {
        ActiveId = activeId ?? ActiveId;
        Json.Save(_paths.AccountsFile, new AccountFile { Accounts = Accounts, ActiveId = ActiveId });
    }

    public void SetActive(string id)
    {
        if (Accounts.Any(account => account.Id == id)) Save(id);
    }

    /// <summary>Offline UUIDs match the vanilla server: v3 MD5 of "OfflinePlayer:&lt;name&gt;".</summary>
    public static string OfflineUuid(string name)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"OfflinePlayer:{name}"));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    public void AddOffline(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length < 3 || trimmed.Length > 16 || !trimmed.All(ch => char.IsLetterOrDigit(ch) || ch == '_'))
        {
            throw new InvalidOperationException("Account name must be 3-16 characters: letters, numbers or underscore, with no spaces.");
        }

        var existing = Accounts.FirstOrDefault(account =>
            account.Type == AccountType.Offline && string.Equals(account.Name, trimmed, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            existing = new Account { Type = AccountType.Offline, Name = trimmed, Uuid = OfflineUuid(trimmed) };
            Accounts.Add(existing);
        }

        Save(existing.Id);
    }

    public void UpsertMicrosoft(Account account)
    {
        var existing = Accounts.FirstOrDefault(item => item.Type == AccountType.Microsoft && item.Uuid == account.Uuid);
        if (existing is null)
        {
            Accounts.Add(account);
            existing = account;
        }
        else
        {
            var id = existing.Id;
            existing.Name = account.Name;
            existing.Uuid = account.Uuid;
            existing.AccessToken = account.AccessToken;
            existing.RefreshToken = account.RefreshToken;
            existing.ExpiresAt = account.ExpiresAt;
            existing.Xuid = account.Xuid;
            existing.Id = id;
        }

        Save(existing.Id);
    }

    public void Remove(string id)
    {
        Accounts.RemoveAll(account => account.Id == id);
        Save(Accounts.FirstOrDefault()?.Id);
    }
}
