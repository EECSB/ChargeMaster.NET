namespace ChargeMaster;

public enum ChargerVariant { Auto, Accucel6_80W, B6Mini, B6AcV2, Ultimate1000W, SkyRc }

/// <summary>Limits are per model, not recommended settings for a connected pack.</summary>
public sealed record DeviceInfo(string Model, ChargerVariant Variant, string Name, string Firmware,
    int HardwareRevision, int CustomerId, int LanguageId, int UpgradeType, bool Encrypted,
    int BalanceChannels, int MaxNickelCells, int MaxLeadCells, int MaxChargeMa, int MaxDischargeMa)
{
    public int Channel { get; init; }
    public int Outputs => ChargerModel.Find(Model)?.Outputs ?? 1;
    public bool Addressed => Variant == ChargerVariant.SkyRc;
    public bool SupportsSettings => Addressed || Model is "100084" or "100008";
    public bool HasBatteryPrograms => Model is not ("200029" or "600153");
    public string Evidence => Model == "100084" && Variant != ChargerVariant.B6Mini
        ? "Turnigy idle reads tested. B6 Mini and program controls are simulation only."
        : "Simulation only. Please contribute a read-only hardware report.";
    public string VerificationGuide => "https://github.com/EECSB/ChargeMaster.NET/blob/main/AGENTS.md";
    internal byte Mask => Addressed ? (byte)(1 << Channel) : (byte)0;
    [System.Text.Json.Serialization.JsonIgnore]
    internal string Fingerprint { get; init; } = "";
    public string GetMachineId() => Fingerprint;
    public bool SupportsReset => Model == "100084" && Variant != ChargerVariant.B6Mini;

    internal static DeviceInfo Decode(byte[] b, ChargerVariant requested)
    {
        string id = System.Text.Encoding.ASCII.GetString(b, 5, 6).TrimEnd('\0', ' ');
        var model = ChargerModel.Find(id) ?? throw new IOException("Unrecognized ChargeMaster model.");
        var variant = id switch
        {
            "100008" => ChargerVariant.B6AcV2,
            "100069" => ChargerVariant.Ultimate1000W,
            // The same core ID appears on two differently rated products.
            "100084" when requested is ChargerVariant.B6Mini or ChargerVariant.Accucel6_80W => requested,
            "100084" => ChargerVariant.Auto,
            _ => ChargerVariant.SkyRc
        };
        if (requested != ChargerVariant.Auto && requested != variant)
            throw new IOException("The USB identity does not match the selected charger.");
        var name = variant switch
        {
            ChargerVariant.Accucel6_80W => "Turnigy Accucel-6 80 W",
            ChargerVariant.B6Mini => "SkyRC B6 Mini",
            ChargerVariant.B6AcV2 => "SkyRC B6AC V2",
            ChargerVariant.Ultimate1000W => "Voltcraft Ultimate 1000 W",
            ChargerVariant.SkyRc => model.Name,
            _ => "B6 Mini / Accucel-6"
        };
        bool eight = variant == ChargerVariant.Ultimate1000W;
        var bytes = b[5..20];
        string fingerprint = Convert.ToHexStringLower(bytes) + unchecked((byte)-bytes.Sum(x => x)).ToString("x2");
        return new DeviceInfo(id, variant, name, FormattableString.Invariant($"{b[16]}.{b[17]:D2}"),
            b[18], b[13] * 256 + b[14], b[15], b[11], b[12] != 0,
            eight ? 8 : 6, eight ? 20 : 15, eight ? 12 : 10,
            variant == ChargerVariant.SkyRc ? 0 : eight ? 40000 : variant == ChargerVariant.Accucel6_80W ? 10000 : 6000,
            variant == ChargerVariant.SkyRc ? 0 : eight ? 8000 : 2000) { Fingerprint = fingerprint };
    }
}

public static class ChargerFault
{
    public static string Describe(int code) => code switch
    {
        11 or 20 or 21 or 22 => "Battery connection interrupted",
        12 => "Invalid cell voltage",
        13 => "Check balance connector",
        14 => "No battery detected",
        15 => "Cell count mismatch",
        16 => "Check main leads",
        17 => "Battery already full",
        18 => "Charging not needed",
        19 => "Cell voltage too high",
        0x100 => "Charger temperature too high",
        0x200 => "External temperature too high",
        0x300 => "Supply voltage too low",
        0x400 => "Supply voltage too high",
        0x500 => "Safety timer reached",
        0x600 => "Capacity limit reached",
        0x700 => "Reversed polarity",
        0x800 => "Control failure",
        0x900 => "Charger malfunction",
        0x1000 => "Input supply failure",
        _ => $"Unknown charger fault 0x{code:X4}"
    };
}
