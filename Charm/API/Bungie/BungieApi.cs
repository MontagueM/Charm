using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Charm.Bungie;

public static class BungieApi
{
    public const string BNetURL = "https://www.bungie.net";
    private const string PlatformUrl = BNetURL + "/Platform";

    // 200 Characters, 205 CharacterEquipment, 305 ItemSockets.
    private const string ProfileComponents = "200,205,305";

    private static HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        HttpClient client = new() { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Charm");
        return client;
    }

    private static string ApiKey { get; } = Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BungieApiKey")?.Value?.Trim() ?? string.Empty;

    public static bool HasApiKey => ApiKey.Length != 0;

    public static bool TryParseBungieName(string input, out string displayName, out short code)
    {
        displayName = string.Empty;
        code = 0;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        input = input.Trim();
        int hashIndex = input.LastIndexOf('#');
        if (hashIndex <= 0 || hashIndex == input.Length - 1)
            return false;

        string codeStr = input[(hashIndex + 1)..];
        if (codeStr.Length > 4 || !short.TryParse(codeStr, out code))
            return false;

        displayName = input[..hashIndex];
        return true;
    }

    public static async Task<List<BungieMembership>> SearchPlayer(string displayName, short code, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { displayName, displayNameCode = code });
        using JsonDocument doc = await Send(HttpMethod.Post, "/Destiny2/SearchDestinyPlayerByBungieName/All/", body, ct);

        List<BungieMembership> cards = doc.RootElement.GetProperty("Response").EnumerateArray()
            .Select(card => new BungieMembership
            {
                MembershipId = card.GetProperty("membershipId").GetString()!,
                MembershipType = card.GetProperty("membershipType").GetInt32(),
                CrossSaveOverride = card.TryGetProperty("crossSaveOverride", out var cso) ? cso.GetInt32() : 0,
                DisplayName = card.TryGetProperty("bungieGlobalDisplayName", out var dn) ? dn.GetString() ?? displayName : displayName,
            })
            .ToList();

        BungieMembership? crossSaved = cards.FirstOrDefault(c => c.CrossSaveOverride != 0 && c.MembershipType == c.CrossSaveOverride);
        return crossSaved is not null ? new List<BungieMembership> { crossSaved } : cards;
    }

    public static async Task<List<BungieCharacter>> GetCharacters(BungieMembership membership, CancellationToken ct = default)
    {
        using JsonDocument doc = await Send(HttpMethod.Get, $"/Destiny2/{membership.MembershipType}/Profile/{membership.MembershipId}/?components={ProfileComponents}", null, ct);

        var response = doc.RootElement.GetProperty("Response");
        List<BungieCharacter> result = new();

        if (!TryGetData(response, "characters", out JsonElement characters))
            return result;

        TryGetData(response, "characterEquipment", out JsonElement equipment);

        JsonElement sockets = default;
        if (response.TryGetProperty("itemComponents", out JsonElement itemComponents))
            TryGetData(itemComponents, "sockets", out sockets);

        foreach (JsonProperty charProp in characters.EnumerateObject())
        {
            JsonElement c = charProp.Value;
            BungieCharacter character = new()
            {
                Membership = membership,
                CharacterId = charProp.Name,
                ClassType = (DestinyClass)c.GetProperty("classType").GetInt32(),
                RaceType = (DestinyRace)c.GetProperty("raceType").GetInt32(),
                GenderType = (DestinyGender)c.GetProperty("genderType").GetInt32(),
                Light = c.TryGetProperty("light", out var light) ? light.GetInt32() : 0,
                EmblemBackgroundPath = c.TryGetProperty("emblemBackgroundPath", out var bg) ? bg.GetString() : null,
                EmblemPath = c.TryGetProperty("emblemPath", out var em) ? em.GetString() : null,
                DateLastPlayed = c.TryGetProperty("dateLastPlayed", out var dlp) && dlp.TryGetDateTime(out var date) ? date : DateTime.MinValue,
            };

            if (equipment.ValueKind == JsonValueKind.Object && equipment.TryGetProperty(charProp.Name, out JsonElement charEquip) && charEquip.TryGetProperty("items", out JsonElement items))
            {
                foreach (JsonElement item in items.EnumerateArray())
                {
                    BungieEquippedItem equipped = new()
                    {
                        ItemHash = item.GetProperty("itemHash").GetUInt32(),
                        ItemInstanceId = item.TryGetProperty("itemInstanceId", out var iid) ? iid.GetString() : null,
                        BucketHash = item.TryGetProperty("bucketHash", out var bh) ? bh.GetUInt32() : 0,
                        OverrideStyleItemHash = item.TryGetProperty("overrideStyleItemHash", out var os) ? os.GetUInt32() : null,
                    };

                    if (equipped.ItemInstanceId is not null
                        && sockets.ValueKind == JsonValueKind.Object
                        && sockets.TryGetProperty(equipped.ItemInstanceId, out JsonElement itemSockets)
                        && itemSockets.TryGetProperty("sockets", out JsonElement socketList))
                    {
                        foreach (JsonElement socket in socketList.EnumerateArray())
                        {
                            if (socket.TryGetProperty("plugHash", out var plug) && (!socket.TryGetProperty("isEnabled", out var enabled) || enabled.GetBoolean()))
                                equipped.PlugHashes.Add(plug.GetUInt32());
                        }
                    }

                    character.Equipment.Add(equipped);
                }
            }

            result.Add(character);
        }

        return result.OrderByDescending(c => c.DateLastPlayed).ToList();
    }

    // Profile components come back as { "data": ... } and 'data' can be missing cus of privacy settings
    private static bool TryGetData(JsonElement parent, string name, out JsonElement data)
    {
        data = default;
        return parent.TryGetProperty(name, out JsonElement component)
            && component.TryGetProperty("data", out data);
    }

    private static async Task<JsonDocument> Send(HttpMethod method, string path, string? jsonBody, CancellationToken ct)
    {
        if (!HasApiKey)
            throw new BungieApiException("No Bungie API key available.");

        using HttpRequestMessage request = new(method, PlatformUrl + path);
        request.Headers.Add("X-API-Key", ApiKey);
        if (jsonBody is not null)
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await Http.SendAsync(request, ct);
        string text = await response.Content.ReadAsStringAsync(ct);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new BungieApiException($"Bungie.net returned {(int)response.StatusCode} (the API may be down).");
        }

        int errorCode = doc.RootElement.TryGetProperty("ErrorCode", out var ec) ? ec.GetInt32() : 0;
        if (errorCode != 1) // 1 Success
        {
            string message = doc.RootElement.TryGetProperty("Message", out var msg) ? msg.GetString() ?? "" : "";
            string status = doc.RootElement.TryGetProperty("ErrorStatus", out var es) ? es.GetString() ?? "" : "";
            doc.Dispose();

            throw new BungieApiException($"{status}: {message}".Trim(' ', ':'), errorCode);
        }

        return doc;
    }
}

public class BungieApiException : Exception
{
    public int ErrorCode { get; }

    public BungieApiException(string message, int errorCode = 0) : base(message)
    {
        ErrorCode = errorCode;
    }
}

public class BungieMembership
{
    public required string MembershipId { get; init; }
    public int MembershipType { get; init; }
    public int CrossSaveOverride { get; init; }
    public string DisplayName { get; init; } = "";

    public string PlatformName => MembershipType switch
    {
        1 => "Xbox",
        2 => "Playstation",
        3 => "Steam",
        4 => "Blizzard",
        5 => "Stadia", // rest in pepperoni
        6 => "Epic",
        _ => "Unknown"
    };
}

public enum DestinyClass { Titan = 0, Hunter = 1, Warlock = 2, Unknown = 3 }
public enum DestinyRace { Human = 0, Awoken = 1, Exo = 2, Unknown = 3 }
public enum DestinyGender { Male = 0, Female = 1, Unknown = 2 }

public class BungieCharacter
{
    public required BungieMembership Membership { get; init; }
    public required string CharacterId { get; init; }
    public DestinyClass ClassType { get; init; }
    public DestinyRace RaceType { get; init; }
    public DestinyGender GenderType { get; init; }
    public int Light { get; init; }
    public string? EmblemBackgroundPath { get; init; }
    public string? EmblemPath { get; init; }
    public DateTime DateLastPlayed { get; init; }
    public List<BungieEquippedItem> Equipment { get; } = new();


    public string ClassName => ClassType.ToString();
    public string Subtitle => $"{RaceType} {GenderType}";
    public string PlatformName => Membership.PlatformName;
    public Uri? EmblemBackgroundUri => EmblemBackgroundPath is null ? null : new Uri(BungieApi.BNetURL + EmblemBackgroundPath);
}

public enum ImportSlotCategory { Other, Armor, Weapons, Ghost, Ship, Sparrow }

public static class DestinyBuckets
{
    public const uint Kinetic = 1498876634;
    public const uint Energy = 2465295065;
    public const uint Power = 953998645;
    public const uint Helmet = 3448274439;
    public const uint Gauntlets = 3551918588;
    public const uint Chest = 14239492;
    public const uint Legs = 20886954;
    public const uint ClassItem = 1585787867;
    public const uint Ghost = 4023194814;
    public const uint Sparrow = 2025709351;
    public const uint Ship = 284967655;

    public static ImportSlotCategory Categorize(uint bucketHash) => bucketHash switch
    {
        Kinetic or Energy or Power => ImportSlotCategory.Weapons,
        Helmet or Gauntlets or Chest or Legs or ClassItem => ImportSlotCategory.Armor,
        Ghost => ImportSlotCategory.Ghost,
        Ship => ImportSlotCategory.Ship,
        Sparrow => ImportSlotCategory.Sparrow,
        _ => ImportSlotCategory.Other
    };
}

public class BungieEquippedItem
{
    public uint ItemHash { get; init; }
    public string? ItemInstanceId { get; init; }
    public uint BucketHash { get; init; }
    public uint? OverrideStyleItemHash { get; init; }
    public List<uint> PlugHashes { get; } = new();
}
