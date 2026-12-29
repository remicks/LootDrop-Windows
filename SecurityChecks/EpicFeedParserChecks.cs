using System.Text.Json;
using System.Text.Json.Nodes;
using LootDrop.Services;

internal static class EpicFeedParserChecks
{
    public static JsonObject Candidate(string id = "good-epic", DateTimeOffset? from = null,
        DateTimeOffset? to = null, long original = 2000, long discounted = 0, long percent = 0)
    {
        var now = DateTimeOffset.UtcNow;
        return new JsonObject
        {
            ["offerType"] = "BASE_GAME", ["title"] = id, ["id"] = id, ["productSlug"] = id,
            ["price"] = new JsonObject
            {
                ["totalPrice"] = new JsonObject { ["originalPrice"] = original, ["discountPrice"] = discounted }
            },
            ["promotions"] = new JsonObject
            {
                ["promotionalOffers"] = new JsonArray(new JsonObject
                {
                    ["promotionalOffers"] = new JsonArray(new JsonObject
                    {
                        ["discountSetting"] = new JsonObject { ["discountPercentage"] = percent },
                        ["startDate"] = (from ?? now.AddDays(-1)).ToString("O"),
                        ["endDate"] = (to ?? now.AddDays(1)).ToString("O")
                    })
                })
            }
        };
    }

    public static byte[] Batch(params JsonNode?[] rows) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        data = new { Catalog = new { searchStore = new { elements = rows } } }
    });

    private static JsonObject Price(JsonObject row) => row["price"]!["totalPrice"]!.AsObject();
    private static JsonObject Promotions(JsonObject row) => row["promotions"]!.AsObject();
    private static JsonArray Groups(JsonObject row) => Promotions(row)["promotionalOffers"]!.AsArray();
    private static JsonArray Offers(JsonObject row) => Groups(row)[0]!["promotionalOffers"]!.AsArray();
    private static JsonObject Offer(JsonObject row) => Offers(row)[0]!.AsObject();

    public static JsonObject MalformedPrice()
    {
        var row = Candidate("bad-epic");
        Price(row).Remove("discountPrice");
        return row;
    }

    public static JsonObject MalformedDate()
    {
        var row = Candidate("bad-epic");
        Offer(row)["endDate"] = "not-a-date";
        return row;
    }

    public static void Run(Action<bool,string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var valid = AdditionalGiveawayService.ParseEpicGiveaways(Batch(Candidate()));
        check(valid.Count == 1 && valid[0].ProviderId == "good-epic" &&
            valid[0].ClaimUrl == "https://store.epicgames.com/en-US/p/good-epic" &&
            valid[0].OriginalValue == 20m && valid[0].ExpiresAtUtc > now.UtcDateTime,
            "Epic valid active timed giveaway preserves identity, route, price and expiry");
        var offsetFrom = now.AddDays(-1).ToOffset(TimeSpan.FromHours(5.5));
        var offsetTo = now.AddDays(1).ToOffset(TimeSpan.FromHours(5.5));
        var offsetRow = Candidate("offset-epic", offsetFrom, offsetTo);
        check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(offsetRow)).Single().ExpiresAtUtc == offsetTo.UtcDateTime,
            "Epic explicit non-UTC offset interpreted as the same UTC expiry");
        var utcRow = Candidate("z-epic");
        Offer(utcRow)["endDate"] = now.AddDays(1).UtcDateTime.ToString("O");
        check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(utcRow)).Single().ExpiresAtUtc == now.AddDays(1).UtcDateTime,
            "Epic UTC Z window parses without PC locale dependence");

        void Reject(byte[] bytes, string description)
        {
            try { AdditionalGiveawayService.ParseEpicGiveaways(bytes); }
            catch (InvalidDataException) { check(true, description); return; }
            throw new Exception("Accepted malformed Epic feed: " + description);
        }

        foreach (var (name, mutate) in new (string, Action<JsonObject>)[]
        {
            ("missing price", row => row.Remove("price")),
            ("null price", row => row["price"] = null),
            ("missing totalPrice", row => row["price"]!.AsObject().Remove("totalPrice")),
            ("malformed totalPrice", row => row["price"]!["totalPrice"] = new JsonArray()),
            ("missing original price", row => Price(row).Remove("originalPrice")),
            ("missing discounted price", row => Price(row).Remove("discountPrice")),
            ("null original price", row => Price(row)["originalPrice"] = null),
            ("string discounted price", row => Price(row)["discountPrice"] = "0"),
            ("fractional original price", row => Price(row)["originalPrice"] = 19.5),
            ("negative original price", row => Price(row)["originalPrice"] = -1),
            ("negative discounted price", row => Price(row)["discountPrice"] = -1),
            ("over-limit original price", row => Price(row)["originalPrice"] = 100_000_001),
            ("discounted price exceeds original", row => Price(row)["discountPrice"] = 2001),
            ("missing promotions", row => row.Remove("promotions")),
            ("malformed promotions", row => row["promotions"] = new JsonArray()),
            ("missing current promotion list", row => Promotions(row).Remove("promotionalOffers")),
            ("null current promotion list", row => Promotions(row)["promotionalOffers"] = null),
            ("malformed current promotion list", row => Promotions(row)["promotionalOffers"] = new JsonObject()),
            ("null promotion group", row => Groups(row)[0] = null),
            ("missing group offer list", row => Groups(row)[0]!.AsObject().Remove("promotionalOffers")),
            ("wrong group offer list", row => Groups(row)[0]!["promotionalOffers"] = "unknown"),
            ("null promotion row", row => Offers(row)[0] = null),
            ("missing discount setting", row => Offer(row).Remove("discountSetting")),
            ("missing discount percentage", row => Offer(row)["discountSetting"]!.AsObject().Remove("discountPercentage")),
            ("string discount percentage", row => Offer(row)["discountSetting"]!["discountPercentage"] = "0"),
            ("negative discount percentage", row => Offer(row)["discountSetting"]!["discountPercentage"] = -1),
            ("over-limit discount percentage", row => Offer(row)["discountSetting"]!["discountPercentage"] = 101),
            ("missing start date", row => Offer(row).Remove("startDate")),
            ("missing end date", row => Offer(row).Remove("endDate")),
            ("null end date", row => Offer(row)["endDate"] = null),
            ("numeric start date", row => Offer(row)["startDate"] = 12345),
            ("invalid end date", row => Offer(row)["endDate"] = "not-a-date"),
            ("date-only start date", row => Offer(row)["startDate"] = now.AddDays(-1).ToString("yyyy-MM-dd")),
            ("time-only end date", row => Offer(row)["endDate"] = "12:00"),
            ("zone-less end date", row => Offer(row)["endDate"] = now.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ss")),
            ("reversed window", row => Offer(row)["endDate"] = now.AddDays(-2).ToString("O")),
            ("zero-duration window", row => Offer(row)["endDate"] = Offer(row)["startDate"]!.DeepClone()),
            ("missing active store route", row => row.Remove("productSlug")),
            ("invalid active store route", row => row["productSlug"] = "../bad")
        })
        {
            var malformed = Candidate("bad-epic");
            mutate(malformed);
            Reject(Batch(malformed), "Epic rejects " + name);
            Reject(Batch(Candidate(), malformed), "Epic rejects entire mixed batch with " + name);
        }
        Reject(Batch(MalformedDate(), Candidate()), "Epic rejects malformed first row even with subsequent valid giveaway");
        var malformedOffer = Candidate("bad-epic");
        Offer(malformedOffer)["endDate"] = "bad";
        Offers(malformedOffer).Insert(0, Offer(Candidate("other")).DeepClone());
        Reject(Batch(malformedOffer), "Epic rejects malformed promotion sibling after valid active promotion");

        foreach (var (name, row) in new (string, JsonNode?)[]
        {
            ("paid game", Candidate(discounted: 1500)),
            ("free-to-play", Candidate(original: 0)),
            ("valid nonzero promotional price", Candidate(percent: 50)),
            ("expired promotion", Candidate(from: now.AddDays(-2), to: now.AddDays(-1))),
            ("future promotion", Candidate(from: now.AddDays(1), to: now.AddDays(2))),
            ("clearly excluded add-on", new JsonObject { ["offerType"] = "ADD_ON" })
        })
        {
            check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(row)).Count == 0,
                "Epic known ineligible " + name + " succeeds as empty");
            check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(row, Candidate())).Count == 1,
                "Epic known ineligible " + name + " does not spoil healthy sibling");
        }
        var noPromotion = Candidate();
        noPromotion["promotions"] = null;
        check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(noPromotion)).Count == 0,
            "Epic explicit null promotions means no promotion");
        var emptyGroups = Candidate();
        Promotions(emptyGroups)["promotionalOffers"] = new JsonArray();
        check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(emptyGroups)).Count == 0,
            "Epic explicit empty current promotions means no active offer");
        var emptyOffers = Candidate();
        Groups(emptyOffers)[0]!["promotionalOffers"] = new JsonArray();
        check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(emptyOffers)).Count == 0,
            "Epic explicit empty promotion group means no active offer");
        check(AdditionalGiveawayService.ParseEpicGiveaways(Batch()).Count == 0,
            "Epic genuinely empty elements remains successful");
        var paid = Candidate(discounted: 1000);
        paid.Remove("promotions");
        check(AdditionalGiveawayService.ParseEpicGiveaways(Batch(paid, Candidate())).Count == 1,
            "Epic paid row needs no irrelevant promotion metadata");
    }
}
