using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FishingAutomation;

internal sealed record ItemStatusRow(string Name, long? Bag, long? CharacterStorage, long? AccountStorage)
{
    public long ObservedTotal => checked((Bag ?? 0) + (CharacterStorage ?? 0) + (AccountStorage ?? 0));
}

internal sealed record ItemStatusSnapshot(string Character, DateTimeOffset CheckedAt, ItemStatusRow[] Items)
{
    public string? StorageGroup { get; init; }
    internal static string? GroupFor(CliIdentityContext identity)
        => string.IsNullOrWhiteSpace(identity.AccountCode) || string.IsNullOrWhiteSpace(identity.RealmName)
            ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new[] { identity.AccountCode, identity.RealmName }))));
    internal bool SameGroup(ItemStatusSnapshot other) => ReferenceEquals(this, other) ||
        (!string.IsNullOrEmpty(StorageGroup) && StorageGroup == other.StorageGroup);
    internal bool Stale => DateTimeOffset.Now - CheckedAt > TimeSpan.FromHours(24);

    // Stored characters may share a warehouse. Only use the selected snapshot for shared counts.
    internal static ItemStatusRow[] Combined(IEnumerable<ItemStatusSnapshot> saved, ItemStatusSnapshot selected)
    {
        var shared = selected.Items.Where(r => r.AccountStorage.HasValue)
            .GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.First().AccountStorage);
        static long? Sum(IEnumerable<long?> values)
        {
            long? result = null;
            foreach (long? n in values)
                if (n.HasValue) result = checked((result ?? 0) + n.Value);
            return result;
        }
        return saved.Where(selected.SameGroup).SelectMany(s => s.Items).GroupBy(r => r.Name)
            .Select(g => new ItemStatusRow(g.Key, Sum(g.Select(r => r.Bag)),
                Sum(g.Select(r => r.CharacterStorage)), shared.GetValueOrDefault(g.Key)))
            .Where(r => r.Bag.HasValue || r.CharacterStorage.HasValue || r.AccountStorage.HasValue)
            .OrderBy(r => r.Name).ToArray();
    }

    internal static ItemStatusRow[] Parse(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("아이템 목록 형식 오류");

        var items = new Dictionary<string, Dictionary<string, long>>(StringComparer.Ordinal);
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("DisplayName", out var name) || name.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("Location", out var location) || location.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("Count", out var count) || count.ValueKind != JsonValueKind.Number ||
                !count.TryGetInt64(out long quantity) || quantity < 0)
                throw new InvalidDataException("아이템 항목 형식 오류");

            string displayName = Regex.Replace(name.GetString()!, @"</?color(?:=[^<>]*)?>", "",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase).Trim();
            if (displayName.EndsWith("영혼석", StringComparison.Ordinal) ||
                displayName.EndsWith("마력석", StringComparison.Ordinal))
                displayName = Regex.Replace(displayName, @"의\s*(영혼석|마력석)$", "의 $1");
            string storage = location.GetString()!;
            if (displayName.Length == 0 || storage is not ("inventory" or "character_storage" or "account_storage"))
                throw new InvalidDataException("아이템 이름 또는 위치를 확인할 수 없습니다.");

            if (!items.TryGetValue(displayName, out var quantities))
                items.Add(displayName, quantities = new(StringComparer.Ordinal));
            quantities[storage] = checked(quantities.GetValueOrDefault(storage) + quantity);
        }

        var rows = items.OrderBy(x => x.Key, StringComparer.CurrentCulture)
            .Select(x => new ItemStatusRow(x.Key, At(x.Value, "inventory"),
                At(x.Value, "character_storage"), At(x.Value, "account_storage"))).ToArray();
        foreach (var row in rows) _ = row.ObservedTotal;
        return rows;

        // A missing row does not establish that a storage location was fully queried.
        static long? At(Dictionary<string, long> quantities, string location) =>
            quantities.TryGetValue(location, out long count) ? count : null;
    }

    internal static string IdentityKey(CliIdentityContext identity)
    {
        if (!identity.HasDurableMultiIdentity)
            throw new InvalidDataException("저장할 캐릭터를 확인할 수 없습니다.");

        string[] parts = identity.CharacterId is { } id
            ? new[] { "id", id }
            : new[] { "name", identity.CharacterName!, identity.RealmName ?? "", identity.AccountCode ?? "" };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts))));
    }
}

internal sealed record ProductionNeed(string Name, long PerWork, long Owned, long Required)
{
    internal long Missing => Math.Max(0, Required - Owned);
    internal static ProductionNeed Calculate(string name, long perWork, long owned, int works)
    {
        if (string.IsNullOrWhiteSpace(name) || perWork <= 0 || owned < 0 || works < 1)
            throw new InvalidDataException("재료 수량 정보가 불완전합니다.");
        return new(name, perWork, owned, checked(perWork * works));
    }
}
