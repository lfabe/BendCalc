using System.Globalization;
using System.Text;
using BendCalc.Geometry;

namespace BendCalc.Dxf;

/// <summary>ASCII DXF AC1015. Model space only, millimetres in the drawing XY plane.</summary>
internal sealed class DrawingWriter
{
    private readonly StringBuilder body = new();
    private readonly List<string> layers = ["0"]; // mandatory DXF layer
    private static readonly Tolerances Tolerance = new();
    private int handle = 0x100;
    private int pairCount;

    private void Begin(string type, string layer)
    {
        if (handle - 0x100 >= DxfExchange.MaxEntities)
            throw new ArgumentException("Слишком много объектов для экспортируемого DXF.");
        if (!layers.Contains(layer)) layers.Add(layer);
        Add(body, 0, type, 5, Hex(handle++), 330, "5", 100, "AcDbEntity", 8, layer);
    }

    internal void Add(string layer, DxfLine line)
    {
        double length = PathOrder.Distance(line.Start, line.End);
        if (!double.IsFinite(length) || length <= 0)
            throw new ArgumentException("На слое " + layer + " есть вырожденный или нечисловой отрезок.");
        Begin("LINE", layer);
        Add(body, 100, "AcDbLine", 10, line.Start.X, 20, line.Start.Y, 30, 0,
            11, line.End.X, 21, line.End.Y, 31, 0);
    }

    internal void Add(string layer, Segment segment)
    {
        if (segment.Center is not Point2 c)
        {
            Add(layer, new DxfLine(segment.Start, segment.End));
            return;
        }
        bool circle = Math.Abs(segment.SweepRadians) == Math.Tau;
        int sign = Math.Sign(segment.SweepRadians);
        Begin(circle ? "CIRCLE" : "ARC", layer);
        // The direction of ARC in OCS is always counter-clockwise. For clockwise
        // geometry, transform world X to object -X and use the negative Z normal.
        Add(body, 100, "AcDbCircle", 10, sign * c.X, 20, c.Y, 30, 0, 40, segment.Radius!.Value,
            210, 0, 220, 0, 230, sign);
        if (!circle)
        {
            double start = Angle(segment.Start), end = Angle(segment.End);
            double actual = (end - start + (end < start ? 360 : 0)) * (Math.PI / 180);
            if (!(actual > 0 && actual < Math.Tau) ||
                Math.Abs(actual - Math.Abs(segment.SweepRadians)) > Tolerance.AngleRadians)
                throw new ArgumentException("Охват дуги не воспроизводится в угловых координатах DXF.");
            Add(body, 100, "AcDbArc", 50, start, 51, end);
        }

        double Angle(Point2 point)
        {
            double a = Math.Atan2(point.Y - c.Y, sign * (point.X - c.X)) * (180 / Math.PI);
            return a < 0 ? a + 360 : a;
        }
    }

    internal byte[] Finish()
    {
        var file = new StringBuilder();
        Add(file, 0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1015",
            9, "$HANDSEED", 5, Hex(handle), 9, "$INSUNITS", 70, 4, 9, "$MEASUREMENT", 70, 1, 0, "ENDSEC");
        Add(file, 0, "SECTION", 2, "TABLES");
        Table("LTYPE", "1", 1);
        Add(file, 0, "LTYPE", 5, "2", 330, "1", 100, "AcDbSymbolTableRecord", 100, "AcDbLinetypeTableRecord",
            2, "CONTINUOUS", 70, 0, 3, "Solid line", 72, 65, 73, 0, 40, 0, 0, "ENDTAB");
        Table("LAYER", "3", layers.Count);
        for (int i = 0; i < layers.Count; i++)
        {
            string layer = layers[i];
            int color = layer switch { "BEND" => 1, "AUX" => 8, "AXIS" => 4, _ => 7 };
            Add(file, 0, "LAYER", 5, Hex(0x10 + i), 330, "3", 100, "AcDbSymbolTableRecord",
                100, "AcDbLayerTableRecord", 2, layer, 70, 0, 62, color, 6, "CONTINUOUS");
        }
        Add(file, 0, "ENDTAB");
        Table("BLOCK_RECORD", "4", 2);
        BlockRecord("5", "*Model_Space");
        BlockRecord("6", "*Paper_Space");
        Add(file, 0, "ENDTAB", 0, "ENDSEC", 0, "SECTION", 2, "BLOCKS");
        Block("5", "7", "8", "*Model_Space");
        Block("6", "9", "A", "*Paper_Space");
        Add(file, 0, "ENDSEC", 0, "SECTION", 2, "ENTITIES");
        file.Append(body);
        Add(file, 0, "ENDSEC", 0, "EOF");
        if (file.Length > DxfExchange.MaxBytes) throw new ArgumentException("DXF превышает ограничение размера.");
        return Encoding.ASCII.GetBytes(file.ToString());

        void Table(string type, string id, int count) =>
            Add(file, 0, "TABLE", 2, type, 5, id, 330, "0", 100, "AcDbSymbolTable", 70, count);
        void BlockRecord(string id, string name) =>
            Add(file, 0, "BLOCK_RECORD", 5, id, 330, "4", 100, "AcDbSymbolTableRecord", 100, "AcDbBlockTableRecord", 2, name);
        void Block(string owner, string begin, string end, string name)
        {
            Add(file, 0, "BLOCK", 5, begin, 330, owner, 100, "AcDbEntity", 8, "0", 100, "AcDbBlockBegin",
                2, name, 70, 0, 10, 0, 20, 0, 30, 0, 3, name, 1, "");
            Add(file, 0, "ENDBLK", 5, end, 330, owner, 100, "AcDbEntity", 8, "0", 100, "AcDbBlockEnd");
        }
    }

    private static string Hex(int value) => value.ToString("X", CultureInfo.InvariantCulture);

    private void Add(StringBuilder target, params object[] pairs)
    {
        pairCount += pairs.Length / 2;
        if (pairCount > DxfExchange.MaxPairs)
            throw new ArgumentException("Превышен лимит групп DXF.");
        foreach (var value in pairs)
        {
            string line = value switch
            {
                int i => i.ToString(CultureInfo.InvariantCulture),
                double n when double.IsFinite(n) => n.ToString("R", CultureInfo.InvariantCulture),
                string s => s,
                _ => throw new ArgumentException("Неверное значение группы DXF.")
            };
            target.Append(line).Append("\r\n");
        }
    }
}
