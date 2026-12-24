using System.Globalization;

namespace PkiFoundryAdcs.Domain;

/// <summary>An IPv4 address space for the lab's internal network, such as 10.10.10.0/24.</summary>
public sealed record LabSubnet(uint Network, int PrefixLength)
{
    public string Cidr => LabNetwork.Format(Network) + "/" + PrefixLength.ToString(CultureInfo.InvariantCulture);

    /// <summary>The address at an offset from the network address, such as .10.</summary>
    public string Address(int offset) => LabNetwork.Format(Network + (uint)offset);

    public string SubnetMask => LabNetwork.Format(uint.MaxValue << (32 - PrefixLength));

    /// <summary>First usable address, reserved for the host on the lab network.</summary>
    public string HostAddress => Address(1);
}

/// <summary>
/// The lab's internal network: one Hyper-V internal switch, and a fixed address for every online server so DNS,
/// the domain controller and the CAs do not depend on DHCP. Offline CAs get no connected adapter.
/// </summary>
public static class LabNetwork
{
    public const string DefaultCidr = "10.10.10.0/24";

    /// <summary>The internal switch the Hyper-V script creates. The host gets the first address on it.</summary>
    public const string SwitchName = "PKI-LabNet";

    /// <summary>The switch a lab from 0.27.0 already has. Its next VM joins the same one.</summary>
    public const string EarlierSwitchName = "P0-LabNet";

    /// <summary>The name the Hyper-V script gives each VM's internal adapter. The guest sees it through device naming.</summary>
    public const string AdapterName = "Lab";

    /// <summary>The name of the optional second adapter.</summary>
    public const string UplinkAdapterName = "Uplink";

    public const string DefaultSwitch = "Default Switch";

    /// <summary>A placeholder for the person's own external switch.</summary>
    public const string ExternalSwitchPlaceholder = "ExternalSwitch";

    public const int MinPrefix = 16;

    /// <summary>A /26 has 62 usable addresses, enough for the highest planned offset.</summary>
    public const int MaxPrefix = 26;

    /// <summary>
    /// The planned host part also identifies the server within a project's VMware MAC block.
    /// Keep assignments stable and unique in the usable /26 range, even for machines with custom IPs.
    /// </summary>
    public static int? Offset(string key) => key switch
    {
        LabNames.DomainController => 10,
        LabNames.Dns => 11,
        LabNames.ChildDomainController => 12,
        LabNames.JumpServer => 15,
        LabNames.RootCa => 20,
        LabNames.PolicyCa => 21,
        LabNames.IssuingCa => 22,
        LabNames.IssuingCa2 => 23,
        LabNames.IssuingCa3 => 24,
        LabNames.IssuingCaDr => 25,
        LabNames.PkiWeb => 30,
        LabNames.Ocsp => 31,
        LabNames.Ndes => 32,
        LabNames.Enrollment => 33,
        LabNames.Nps => 34,
        LabNames.OcspPqc => 35,
        LabNames.SmtpRelay => 36,
        LabNames.PkiWebDr => 37,
        LabNames.OcspDr => 38,
        LabNames.HsmSimulator => 39,
        LabNames.Member => 40,
        LabNames.Client => 50,
        _ => null
    };

    /// <summary>Reads an address space. The error says why it cannot be used, or is null.</summary>
    public static LabSubnet? Parse(string? text, out string? error)
    {
        error = null;
        var value = string.IsNullOrWhiteSpace(text) ? DefaultCidr : text.Trim();
        var parts = value.Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix)
            || TryAddress(parts[0]) is not { } address)
        {
            error = "Type the lab network as an IPv4 address space, such as " + DefaultCidr + ".";
            return null;
        }

        if (prefix is < MinPrefix or > MaxPrefix)
        {
            error = "Use a prefix from /" + MinPrefix + " to /" + MaxPrefix + " for the lab network. A /24 suits most labs.";
            return null;
        }

        var mask = uint.MaxValue << (32 - prefix);
        if ((address & ~mask) != 0)
        {
            error = value + " is not the start of its range. Use " + Format(address & mask) + "/" + prefix + ".";
            return null;
        }

        var first = address >> 24;
        var second = (address >> 16) & 0xFF;
        var isPrivate = first == 10 || (first == 172 && second is >= 16 and <= 31) || (first == 192 && second == 168);
        if (!isPrivate)
        {
            error = value + " is not a private address space. Use one in 10.0.0.0/8, 172.16.0.0/12, or 192.168.0.0/16.";
            return null;
        }

        return new LabSubnet(address, prefix);
    }

    /// <summary>
    /// The problem with a server address on the lab network, or null when it can be used: an IPv4 address inside the
    /// subnet that is not the network address, the broadcast address, or the host's address.
    /// </summary>
    public static string? CheckAddress(LabSubnet subnet, string text)
    {
        if (TryAddress(text.Trim()) is not { } address)
            return text.Trim() + " is not an IPv4 address.";
        var mask = uint.MaxValue << (32 - subnet.PrefixLength);
        if ((address & mask) != subnet.Network)
            return text.Trim() + " is outside the lab network " + subnet.Cidr + ".";
        if (address == subnet.Network)
            return text.Trim() + " is the network address of " + subnet.Cidr + ".";
        if (address == (subnet.Network | ~mask))
            return text.Trim() + " is the broadcast address of " + subnet.Cidr + ".";
        if (Format(address) == subnet.HostAddress)
            return text.Trim() + " is reserved for the lab host.";
        return null;
    }

    /// <summary>The address in its usual form, such as 10.10.10.7 for 010.010.010.007.</summary>
    public static string Normalize(string text) => TryAddress(text.Trim()) is { } address ? Format(address) : text.Trim();

    public static string Format(uint address) => string.Join(".",
        (address >> 24).ToString(CultureInfo.InvariantCulture),
        ((address >> 16) & 0xFF).ToString(CultureInfo.InvariantCulture),
        ((address >> 8) & 0xFF).ToString(CultureInfo.InvariantCulture),
        (address & 0xFF).ToString(CultureInfo.InvariantCulture));

    private static uint? TryAddress(string text)
    {
        var octets = text.Split('.');
        if (octets.Length != 4)
            return null;
        uint value = 0;
        foreach (var octet in octets)
        {
            if (octet.Length is 0 or > 3 || !uint.TryParse(octet, NumberStyles.None, CultureInfo.InvariantCulture, out var part) || part > 255)
                return null;
            value = (value << 8) | part;
        }

        return value;
    }
}
