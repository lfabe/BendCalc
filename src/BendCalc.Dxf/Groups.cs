using System.Globalization;
using System.Text;

namespace BendCalc.Dxf;

internal sealed class DxfProblem(string message, int? line = null, string target = "file",
    string code = "BC-015", string hint = "Проверьте состав, единицы и структуру чертежа.") : Exception(message)
{
    internal DxfDiagnostic Diagnostic { get; } = new(code, target, message, hint, true, line);
}

internal readonly record struct Group(int Code, string Value, int Line)
{
    internal int Integer()
    {
        if (!int.TryParse(Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
            throw new DxfProblem($"Ожидалось целое число в группе {Code}.", Line);
        return value;
    }

    internal double Number()
    {
        if (!double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
            !double.IsFinite(value))
            throw new DxfProblem($"Недопустимое число в группе {Code}.", Line);
        if (value == 0)
        {
            foreach (char c in Value)
            {
                if (c is 'e' or 'E') break;
                if (c is >= '1' and <= '9')
                    throw new DxfProblem($"Потеря точности в группе {Code}.", Line);
            }
        }
        return value;
    }

    internal static List<Group> Read(byte[] bytes)
    {
        foreach (byte b in bytes)
            if (b is < 32 and not (9 or 10 or 13) or > 126)
                throw new DxfProblem("Требуется текстовый ASCII DXF без двоичных данных и расширенной кодировки.");

        using var text = new StringReader(Encoding.ASCII.GetString(bytes));
        var groups = new List<Group>();
        bool ended = false;
        int line = 0, applicationDepth = 0;
        while (text.ReadLine() is { } codeLine)
        {
            ++line;
            if (line > 2 * DxfExchange.MaxPairs) throw new DxfProblem("Превышен лимит групп DXF.", line);
            if (ended) throw new DxfProblem("После EOF присутствуют дополнительные данные.", line);
            if (codeLine.Length > 4096 || !int.TryParse(codeLine.Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out int code) || code is < 0 or > 1071)
                throw new DxfProblem("Неверный код группы.", line);
            string value = text.ReadLine() ?? throw new DxfProblem("Нет значения после кода группы.", line);
            if (value.Length > 4096) throw new DxfProblem("Строка DXF длиннее 4096 символов.", line + 1);
            value = value.Trim();
            // Inside group 102, even a geometric code or a 330 reactor pointer
            // belongs to the application, not to this record. Never let a
            // container swallow the start of a different record or section.
            if (code == 102)
            {
                if (value == "}" && applicationDepth > 0) --applicationDepth;
                else if (value.Length > 1 && value[0] == '{' && !value.AsSpan(1).ContainsAny('{', '}'))
                    ++applicationDepth;
                else throw new DxfProblem("Некорректная граница служебной группы 102.", line);
            }
            else if (applicationDepth != 0)
            {
                if (code == 0)
                    throw new DxfProblem("Служебная группа 102 не закрыта до следующей записи.", line);
            }
            else if (code != 999) groups.Add(new(code, value, line));
            ended = code == 0 && value.Equals("EOF", StringComparison.OrdinalIgnoreCase);
            ++line;
        }
        if (!ended) throw new DxfProblem("Файл завершился без EOF.", line);
        return groups;
    }
}

internal sealed record Record(string Kind, int Line, List<Group> Groups)
{
    internal Group? One(int code)
    {
        Group? value = null;
        foreach (var group in Groups)
        {
            if (group.Code != code) continue;
            if (value is not null) throw new DxfProblem($"Повторена одиночная группа {code}.", group.Line);
            value = group;
        }
        return value;
    }

    internal double Number(int code) =>
        One(code)?.Number() ?? throw new DxfProblem($"Не задана группа {code}.", Line);
    internal double Number(int code, double defaultValue) => One(code)?.Number() ?? defaultValue;
    internal int Integer(int code, int defaultValue) => One(code)?.Integer() ?? defaultValue;

    internal static List<Record> Read(List<Group> groups, int start, int end)
    {
        var result = new List<Record>();
        for (int i = start; i < end;)
        {
            var tag = groups[i++];
            if (tag.Code != 0 || tag.Value.Length is 0 or > 128)
                throw new DxfProblem("Ожидался непустой тип объекта в группе 0.", tag.Line);
            int first = i;
            while (i < end && groups[i].Code != 0) i++;
            result.Add(new Record(tag.Value.ToUpperInvariant(), tag.Line, groups.GetRange(first, i - first)));
        }
        return result;
    }
}
