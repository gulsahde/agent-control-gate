using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Gate.Policies;

/// <summary>
/// Reads approval-matrix.yaml. Any doubt about the file is an error, never a default:
/// a policy that loads with a typo would silently approve the wrong bills.
/// </summary>
public static partial class ApprovalMatrixLoader
{
    private const int MaxExpiryHours = 720;

    public static ApprovalMatrix Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new PolicyException($"Policy file not found: {path}");
        }

        return Parse(File.ReadAllText(path));
    }

    public static ApprovalMatrix Parse(string yaml)
    {
        MatrixFile file;
        try
        {
            // Unknown keys and duplicate keys are errors, so a typo cannot drop a rule.
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .WithDuplicateKeyChecking()
                .Build();
            file = deserializer.Deserialize<MatrixFile?>(yaml)
                ?? throw new PolicyException("The approval matrix is empty.");
        }
        catch (YamlException error)
        {
            throw new PolicyException($"The approval matrix is not valid YAML: {error.Message}", error);
        }

        if (file.Currency is not { } currency || !CurrencyCode().IsMatch(currency))
        {
            throw new PolicyException("currency must be a three-letter code such as EUR.");
        }

        if (file.Bands is not { Count: > 0 } bands)
        {
            throw new PolicyException("bands must list at least one band.");
        }

        var result = bands.Select((band, index) => ToBand(band, index)).ToList();
        if (result[0].From != 0.01m)
        {
            throw new PolicyException("The first band must start at 0.01, so that every amount has a band.");
        }

        for (var i = 1; i < result.Count; i++)
        {
            if (result[i].From <= result[i - 1].From)
            {
                throw new PolicyException($"Band {i + 1} must start above band {i}.");
            }
        }

        var approval = ToApprovalSettings(file.Approval);
        foreach (var band in result.Where(b => b.Approver is not null))
        {
            if (!approval.Roles.Contains(band.Approver!))
            {
                throw new PolicyException($"Approver '{band.Approver}' is not listed in approval.roles.");
            }
        }

        return new ApprovalMatrix(currency, result, approval, VersionOf(yaml));
    }

    private static ApprovalSettings ToApprovalSettings(ApprovalFile? approval)
    {
        if (approval?.ExpiresAfterHours is not ({ } hours and >= 1 and <= MaxExpiryHours))
        {
            throw new PolicyException($"approval.expires_after_hours must be between 1 and {MaxExpiryHours}.");
        }

        if (approval.Roles is not { Count: > 0 } roles || !roles.All(role => RoleName().IsMatch(role)))
        {
            throw new PolicyException("approval.roles must list role names, lowest to highest.");
        }

        if (roles.Distinct().Count() != roles.Count)
        {
            throw new PolicyException("approval.roles lists a role twice.");
        }

        return new ApprovalSettings(TimeSpan.FromHours(hours), roles);
    }

    private static ApprovalBand ToBand(BandFile band, int index)
    {
        var name = $"Band {index + 1}";
        if (band.From is not { } from || from < 0.01m || decimal.Round(from, 2) != from)
        {
            throw new PolicyException($"{name}: from must be an amount of at least 0.01 with two decimals at most.");
        }

        switch (band.Outcome)
        {
            case "allow" when band.Approver is null:
                return new ApprovalBand(from, Outcome.Allow, null);
            case "allow":
                throw new PolicyException($"{name}: an allow band has no approver.");
            case "require_approval" when band.Approver is { } approver && RoleName().IsMatch(approver):
                return new ApprovalBand(from, Outcome.RequireApproval, approver);
            case "require_approval":
                throw new PolicyException($"{name}: approver must be a role name such as finance_director.");
            default:
                throw new PolicyException($"{name}: outcome must be allow or require_approval.");
        }
    }

    // Git may check the file out with CRLF on Windows and LF on Linux.
    // The version must not depend on the machine.
    private static string VersionOf(string yaml)
    {
        var bytes = Encoding.UTF8.GetBytes(yaml.Replace("\r\n", "\n"));
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyCode();

    [GeneratedRegex("^[a-z][a-z_]*$")]
    private static partial Regex RoleName();

    private sealed class MatrixFile
    {
        public string? Currency { get; set; }

        public List<BandFile>? Bands { get; set; }

        public ApprovalFile? Approval { get; set; }
    }

    private sealed class ApprovalFile
    {
        public int? ExpiresAfterHours { get; set; }

        public List<string>? Roles { get; set; }
    }

    private sealed class BandFile
    {
        public decimal? From { get; set; }

        public string? Outcome { get; set; }

        public string? Approver { get; set; }
    }
}
