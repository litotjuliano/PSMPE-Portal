using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Interfaces;

namespace PSMPE.Portal.Application.Members;

/// <summary>
/// The parts of the membership certificate that change with the officers or the year: who signs and the
/// yearly theme line. Read from SystemConfig (keys below) so a change needs no deploy; each falls back to
/// the value on the current template. There is no editor UI - change the row directly, as with the grace
/// period (see MembershipGracePeriod). Not cached: read once per certificate download.
/// </summary>
public record CertificateSettings(
    string SecretaryName, string SecretaryTitle, string PresidentName, string PresidentTitle, string Theme)
{
    public static readonly CertificateSettings Defaults = new(
        "MP JOENHEL T. VILLAGARCIA", "National Secretary",
        "MP RICARDO D. TAYTAY", "National President",
        "Theme: “Master Plumbers and Plumbing Engineers: Sustaining Career Progression and Specialization Leading to International Standard Recognition”");

    public static async Task<CertificateSettings> GetAsync(IApplicationDbContext db, CancellationToken cancellationToken = default)
    {
        var rows = await db.SystemConfigs.AsNoTracking()
            .Where(c => c.Key.StartsWith("Certificate."))
            .ToDictionaryAsync(c => c.Key, c => c.Value, cancellationToken);

        string Pick(string key, string fallback) =>
            rows.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

        return new CertificateSettings(
            Pick("Certificate.SecretaryName", Defaults.SecretaryName),
            Pick("Certificate.SecretaryTitle", Defaults.SecretaryTitle),
            Pick("Certificate.PresidentName", Defaults.PresidentName),
            Pick("Certificate.PresidentTitle", Defaults.PresidentTitle),
            Pick("Certificate.Theme", Defaults.Theme));
    }
}
