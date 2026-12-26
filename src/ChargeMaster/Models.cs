namespace ChargeMaster;

/// <summary>Reference IDs and provisional output counts. Always check the physical label.</summary>
public sealed record ChargerModel(string Core, string Name, int Outputs)
{
    public static IReadOnlyList<ChargerModel> All { get; } = Array.AsReadOnly<ChargerModel>(
    [
        new("100064", "B6", 1),
        new("6x80+", "6x80+", 1),
        new("100084", "B6 Mini", 1),
        new("100008", "B6AC V2", 1),
        new("100087", "Ultimate Duo 1400W", 2),
        new("100089", "D100", 2),
        new("100097", "D200", 2),
        new("100104", "Q200", 4),
        new("100123", "D400", 2),
        new("100125", "D250", 2),
        new("100131", "D100 V2", 2),
        new("100157", "D260", 2),
        new("100158", "Q200 V2", 4),
        new("100160", "B6AC+", 1),
        new("100173", "PC1500", 2),
        new("100182", "T1000 Maestro", 2),
        new("100185", "NC2500 Pro", 4),
        new("100188", "PC3000H", 2),
        new("100196", "D200neo", 2),
        new("100197", "Q200neo", 4),
        new("100198", "B6neo", 1),
        new("100199", "D100neo", 2),
        new("100200", "B6ACneo", 1),
        new("100201", "D750 MIX", 2),
        new("100202", "S100neo", 1),
        new("100203", "D200neo", 2),
        new("100204", "ZX-3000H", 1),
        new("100208", "P2X", 2),
        new("100211", "B6neo+", 1),
        new("100212", "M15-1200W", 1),
        new("100213", "GMA620MP", 2),
        new("100216", "JY-PC3000W", 1),
        new("100220", "PC1080neo", 2),
        new("100221", "PC3020-1", 1),
        new("100222", "YZ-114PLUS", 1),
        new("100223", "Q100neo", 4),
        new("100225", "B6neo 2", 1),
        new("100226", "PC1500neo", 2),
        new("100227", "PC3020-2", 1),
        new("600153", "BD380", 1),
        new("200029", "PSU2000", 1),
        new("100231", "PC7200", 2),
        new("100236", "CH003", 1),
        new("100237", "CH005", 1),
        new("100239", "CH007", 1),
        new("100069", "Voltcraft Ultimate 1000 W", 1)
    ]);

    public static ChargerModel? Find(string core) => All.FirstOrDefault(x => x.Core == core);
}
