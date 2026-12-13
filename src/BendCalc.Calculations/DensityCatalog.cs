using System.Collections.Immutable;

namespace BendCalc.Calculations;

/// <summary>
/// Individual published values from docs/SOURCES.md, not generic properties of a metal family.
/// Version identifies the BendCalc record. Publication revisions are stated only where documented.
/// </summary>
public static class DensityCatalog
{
    public const string Version = "1.0.0";

    public static ImmutableArray<DensityRecord> All { get; } =
    [
        new("am.mbq", "MBQ", "Углеродистый или низколегированный пруток", 7850,
            "https://long-canada.arcelormittal.com/wp-content/uploads/2025/01/ArcelorMittal-EPD_Rebar_MBQ_WireRods_Sept25_2024.pdf#page=7",
            Version, "ArcelorMittal EPD, с. 7. Значение для указанного прутка MBQ.", MaterialDataKind.Published),
        new("hydro.en-aw-6063", "EN AW-6063", "Прессованный профиль", 2700,
            "https://www.hydro.com/globalassets/08-about-hydro/hydro-worldwide/austria/nenzing/alloy-data-sheets/hydro-en-aw-6063.pdf#page=2",
            Version, "Hydro EN AW-6063, редакция 4, с. 2. Плотность при 20 °C для указанного профиля.", MaterialDataKind.Published),
        new("aperam.hrap-304", "Нержавеющая сталь 304", "HRAP", 7900,
            "https://www.aperam.com/sites/default/files/documents/Aperam_EPD_HRAP_304_Series.pdf#page=4",
            Version, "Aperam EPD HRAP 304, с. 4. Плотность при 20 °C для состояния HRAP.", MaterialDataKind.Published),
        new("aurubis.cu-etp", "Cu-ETP PNA 213", "Проволока", 8940,
            "https://www.aurubis.com/pt/dam/jcr%3A9e7f6dc8-3224-4db3-bc08-66453148ae45/PNA%20213_CuETP_C11000-En.pdf#page=1",
            Version, "Aurubis Cu-ETP PNA 213, с. 1. Проволока Cu-ETP: документированный диапазон Ø2…18 мм.", MaterialDataKind.Published)
    ];

    public static bool IsReservedId(string? id) =>
        All.Any(entry => string.Equals(entry.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Conservative product-form scope, not a stock availability or manufacturing claim.
    /// MBQ sizes: ArcelorMittal EPD p. 7 (metres converted to mm); HRAP: Aperam EPD p. 4.
    /// For rectangles SizeMm is stock width and HeightMm is stock thickness, independent of placement.
    /// </summary>
    public static bool SupportsSection(DensityRecord density, MassSection section) =>
        All.Contains(density) && density.Id switch
        {
            "am.mbq" => section is { Kind: MassSectionKind.Round, SizeMm: >= 20 and <= 100 }
                or { Kind: MassSectionKind.Rectangle, SizeMm: >= 40 and <= 150, HeightMm: >= 6 and <= 50 },
            "hydro.en-aw-6063" => MassCalculation.IsNamedProfile(section),
            "aperam.hrap-304" => section is
                { Kind: MassSectionKind.Rectangle, SizeMm: > 0 and <= 2000, HeightMm: >= .3 and <= 13 },
            "aurubis.cu-etp" => section is { Kind: MassSectionKind.Round, SizeMm: >= 2 and <= 18 },
            _ => false
        };
}
