using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using LootDrop.Models;

namespace LootDrop.Services;

public static class WishlistReminderPolicy
{
    internal static readonly TimeSpan Window = TimeSpan.FromHours(24);
    internal static readonly TimeSpan MinimumInterval = TimeSpan.FromHours(6);
    public sealed record Candidate(string Id, string Title, DateTimeOffset Expires);

    public static Candidate[] Due(IEnumerable<GameOffer> offers, DateTimeOffset now,
        IReadOnlyDictionary<string, DateTimeOffset> sent, DateTimeOffset? lastReminder)
    {
        if (lastReminder is { } last && now < last + MinimumInterval) return Array.Empty<Candidate>();
        return offers.Where(o => o.IsWishlisted && !o.IsClaimed && !o.IsReportedNotFree && !o.IsVerificationRejected &&
               !o.ClaimLinkBroken && o.IsInLiveFeed && !o.IsCached && o.ExpiresAtUtc is { Kind: DateTimeKind.Utc })
            .Select(o =>
            {
                var expiration = new DateTimeOffset(o.ExpiresAtUtc!.Value);
                var identity = OfferIdentity.Key(o);
                var data = identity + "\n" + expiration.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture);
                return new Candidate(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data))), o.Title, expiration);
            })
            .Where(o => o.Expires > now && o.Expires <= now + Window && !sent.ContainsKey(o.Id))
            .GroupBy(o => o.Id, StringComparer.Ordinal).Select(g => g.First()).OrderBy(x => x.Expires).ToArray();
    }
}
