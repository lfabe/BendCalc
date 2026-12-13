namespace BendCalc.Optimization;

/// <summary>Совместимость проверяется точным совпадением трёх идентификаторов справочника.</summary>
public sealed record StockKey(string Material, string Condition, string Profile);

/// <summary>Архивная, частичная или недействительная строка не образует потребности для раскроя.</summary>
public enum BlankState { Invalid, Partial, Archived, Geometric, Profiled }

public enum StockOrigin { Purchase, Remnant }

/// <summary>
/// PurchasedLength — полная длина закупаемых хлыстов, не их количество.
/// Cost — стоимость всех использованных позиций, в том числе возвратных с указанной ценой.
/// IrrecoverableWaste — обе торцовки, пропилы разделения и непригодные концы.
/// </summary>
public enum CuttingObjective { PurchasedLength, Cost, IrrecoverableWaste }

/// <summary>
/// Optimal — полное доказанное решение; Feasible — полное без доказательства оптимальности.
/// Infeasible — доказан дефицит или геометрическая невозможность; Indeterminate — полное
/// решение до остановки не найдено. В последних двух случаях карта может быть частичной.
/// </summary>
public enum CuttingStatus { InvalidInput, Optimal, Feasible, Infeasible, Indeterminate }

/// <summary>Ограничения объединяются по независимым группам сортамента.</summary>
[Flags]
public enum CuttingStop { Complete = 0, InvalidInput = 1, NodeLimit = 2, PieceLimit = 4 }

/// <summary>Явная длина целой заготовки после выбора пользователем расчётной модели, в мм.</summary>
public sealed record CutDemand(string Id, StockKey Key, decimal LengthMm, int Quantity, BlankState State);

/// <summary>
/// Одна позиция с конечным запасом одинаковых хлыстов. Цена за целый хлыст в валюте задания.
/// Для возвратного остатка указывают 0 или явную учётную цену; в закупку он не входит.
/// Каждая ненулевая торцовка — полный припуск, утрачиваемый с соответствующего конца,
/// уже включая потери на торцовочный рез. Пропил этого реза повторно не списывается.
/// </summary>
public sealed record StockItem(
    string Id, StockKey Key, decimal LengthMm, int Quantity, decimal CostPerBar,
    StockOrigin Origin, decimal StartTrimMm = 0, decimal EndTrimMm = 0);

/// <summary>
/// После торцовки для n заготовок без хвоста достаточно n−1 разделительных резов.
/// При отделении от хвоста требуется ещё один полный пропил. Зазор меньше его ширины
/// не разрешает ни заужать пропил, ни удлинять заготовку, ни менять торцовку.
/// Если зазор в точности равен пропилу, хвост равен нулю, а рез всё равно есть.
/// При нулевой ширине разделительные операции по-прежнему считаются.
/// Возвратный остаток положителен и не короче MinimumReturnMm. Все размеры в мм.
/// NodeLimit ограничивает число проверок вариантов точного поиска на всё задание;
/// ноль запрашивает только эвристику. Отмена прерывает весь вызов без публикации карты.
/// </summary>
public sealed record CuttingRequest(
    IReadOnlyList<CutDemand> Demands, IReadOnlyList<StockItem> Stock,
    decimal KerfMm, decimal MinimumReturnMm, CuttingObjective Objective,
    string Currency = "RUB", long NodeLimit = 250_000);

/// <summary>Номер экземпляра в потребности начинается с единицы.</summary>
public sealed record CutPiece(string DemandId, int Ordinal, decimal LengthMm);

/// <summary>
/// Строка фактической карты. StockOrdinal — номер хлыста в позиции, начиная с единицы.
/// Stock.LengthMm = ProductMm + TrimMm + KerfLossMm + ReusableMm + WasteTailMm.
/// </summary>
public sealed record CutBar(
    StockItem Stock, int StockOrdinal, IReadOnlyList<CutPiece> Pieces,
    decimal KerfMm, int SeparationCuts, decimal ReusableMm, decimal WasteTailMm)
{
    public decimal ProductMm => Pieces.Sum(p => p.LengthMm);
    public decimal PurchasedMm => Stock.Origin == StockOrigin.Purchase ? Stock.LengthMm : 0;
    public decimal TrimMm => Stock.StartTrimMm + Stock.EndTrimMm;
    public decimal KerfLossMm => KerfMm * SeparationCuts;
    public int FacingCuts => (Stock.StartTrimMm > 0 ? 1 : 0) + (Stock.EndTrimMm > 0 ? 1 : 0);
    /// <summary>Все операции с учётом торцовочных; число резов между деталями и хвостом — SeparationCuts.</summary>
    public int CutCount => SeparationCuts + FacingCuts;
    public decimal IrrecoverableWasteMm => TrimMm + KerfLossMm + WasteTailMm;
}

public sealed record CuttingTotals(
    decimal StockMm, decimal PurchasedMm, int PurchasedBars, decimal ProductMm, decimal TrimMm,
    decimal KerfLossMm, decimal ReusableMm, decimal WasteTailMm, decimal Cost,
    int CutCount, int SeparationCuts)
{
    public int FacingCuts => CutCount - SeparationCuts;
    public decimal IrrecoverableWasteMm => TrimMm + KerfLossMm + WasteTailMm;
}

public sealed record CutShortage(string DemandId, int Quantity);
public enum CuttingScope { Request, Demand, Stock, Search }

/// <summary>RowIndex — исходная позиция в таблице с нуля; различает даже дубли ID.</summary>
public sealed record CuttingDiagnostic(
    string Code, string Message, CuttingScope Scope, string? RowId = null, int? RowIndex = null);

/// <summary>
/// При ошибке ввода состав исправных строк доступен в AcceptedDemands, но автоматического
/// расчёта по их подмножеству нет. При неполном покрытии Totals описывает только показанную
/// часть карты, Unfilled — дефицит именно этой карты, не доказанный минимум недостающего
/// сырья. ObjectiveValue выдаётся исключительно для полного покрытия.
/// </summary>
public sealed record CuttingResult(
    CuttingStatus Status, CuttingStop Stop, CuttingObjective Objective, string ObjectiveUnit,
    decimal? ObjectiveValue, string Currency, decimal KerfMm, decimal MinimumReturnMm,
    IReadOnlyList<CutBar> Bars, CuttingTotals? Totals, IReadOnlyList<CutDemand> AcceptedDemands,
    IReadOnlyList<CutShortage> Unfilled, IReadOnlyList<CuttingDiagnostic> Diagnostics, long NodesVisited)
{
    public bool IsComplete => Status is CuttingStatus.Optimal or CuttingStatus.Feasible;
    public const string MethodId = "CALC-CUT-1D";
    public const string MethodVersion = "1.0.0";
    public const string CutRule =
        "Торцовки включают свои пропилы. Между заготовками по одному резу. " +
        "При точном выходе в торец последнего реза нет, иначе нужен полный пропил. " +
        "Положительный остаток от заданного порога включительно считается возвратным.";
}
