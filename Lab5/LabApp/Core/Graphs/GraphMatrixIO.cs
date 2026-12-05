using System.Text;
using System.Text.RegularExpressions;

namespace LabApp.Core.Graphs;

/// <summary>Матрица смежности: подписи строк/столбцов и квадратная таблица весов.</summary>
public sealed record AdjMatrix(IReadOnlyList<string> Rows, IReadOnlyList<string> Cols, IReadOnlyList<IReadOnlyList<int>> Data);

/// <summary>Матрица инцидентности: строки — вершины, столбцы — рёбра, легенда расшифровывает e1, e2…</summary>
public sealed record IncMatrix(IReadOnlyList<string> Rows, IReadOnlyList<string> Cols, IReadOnlyList<string> Legend, IReadOnlyList<IReadOnlyList<int>> Data);

/// <summary>Ребро в матричном представлении: индексы вершин (с нуля) и вес.</summary>
public sealed record MatrixEdge(int From, int To, int W);

/// <summary>Итог разбора матрицы: либо список ошибок, либо готовые данные для сборки графа.</summary>
public sealed record MatrixParseResult(
    bool Ok,
    List<string> Errors,
    List<string> Warnings,
    bool Directed,
    List<string> Names,
    List<MatrixEdge> Edges);

/// <summary>
/// Разбор и проверка введённых матриц (смежности и инцидентности) и построение
/// матриц из модели графа. Поддерживаются необязательные заголовки: первая строка
/// и/или первый столбец из текстовых меток. Числа — целые; разделители — пробел,
/// запятая, точка с запятой или табуляция.
/// </summary>
public static partial class GraphMatrixIO
{
    [GeneratedRegex(@"^[+-]?[0-9]+$")]
    private static partial Regex IntRegex { get; }

    [GeneratedRegex(@"[\s;,]+")]
    private static partial Regex SeparatorRegex { get; }

    /// <summary>Строка целиком — целое число (со знаком или без)?</summary>
    public static bool IsInt(string? s) => s != null && IntRegex.IsMatch(s.Trim());

    /// <summary>Разбор введённой матрицы. Возвращает Ok=false со списком ошибок или Ok=true с данными графа.</summary>
    public static MatrixParseResult ParseMatrixInput(string? text, string type)
    {
        var errors = new List<string>();
        // Нормализация символов, которые часто приносятся вставкой из Word:
        // неразрывные пробелы, длинные тире и «типографский» минус, BOM в начале.
        string normalized = (text ?? string.Empty)
            .TrimStart('\uFEFF')
            .Replace("\u00A0", " ").Replace("\u2007", " ").Replace("\u202F", " ").Replace("\u2009", " ")
            .Replace('\u2212', '-').Replace('\u2013', '-').Replace('\u2014', '-');
        var lines = normalized.Split(["\r\n", "\n", "\r"], StringSplitOptions.None)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        if (lines.Count == 0)
            return Fail(["Ввод пуст — вставьте матрицу или выберите пресет."]);

        var grid = lines.Select(l => SeparatorRegex.Split(l).Where(t => t.Length > 0).ToList()).ToList();

        // Заголовочная строка (метки столбцов)?
        bool hasHeader = grid[0].Any(t => !IsInt(t));
        var body = hasHeader ? grid.Skip(1).ToList() : grid.ToList();
        List<string>? colLabels = hasHeader ? grid[0].ToList() : null;

        if (body.Count == 0)
            return Fail(["Первая строка распознана как заголовок, но под ней нет числовых строк."]);

        // Метки строк? Первый столбец должен быть однородным.
        string First(List<string> r) => r.Count > 0 ? r[0] : string.Empty;
        bool mixed = body.Any(r => IsInt(First(r))) && body.Any(r => !IsInt(First(r)));
        if (mixed)
            return Fail(["Первый столбец должен быть либо всюду числовым (без меток строк), либо всюду текстовым (метки вершин)."]);
        bool hasRowLabels = body.All(r => !IsInt(First(r)));
        var rowLabels = hasRowLabels ? body.Select(First).ToList() : null;
        var rows = body.Select(r => hasRowLabels ? r.Skip(1).ToList() : r).ToList();

        int width = rows[0].Count;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Count != width)
                errors.Add($"Строка {i + 1}: ожидалось {width} значений, найдено {rows[i].Count} — все строки должны быть одной длины.");
        }
        if (width == 0)
            return Fail(["В матрице нет ни одного числового столбца."]);
        if (errors.Count > 0)
            return Fail(errors);

        // Метки вершин: сначала метки строк, затем — заголовок, иначе номера 1..n
        var names = new List<string>();
        void CheckLabels(List<string> labels, string what)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                string nm = labels[i].Trim();
                if (nm.Length == 0)
                {
                    errors.Add($"{what} {i + 1}: пустая метка вершины.");
                    names.Add("?" + (i + 1));
                    continue;
                }
                if (nm.Length > GraphState.MaxNameLength)
                {
                    errors.Add($"{what} {i + 1}: метка «{nm}» длиннее {GraphState.MaxNameLength} символов.");
                    names.Add(nm[..GraphState.MaxNameLength]);
                    continue;
                }
                if (names.Contains(nm))
                    errors.Add($"Метка «{nm}» встречается больше одного раза — имена вершин должны различаться.");
                names.Add(nm);
            }
        }
        if (rowLabels != null)
            CheckLabels(rowLabels, "Строка");
        else if (colLabels != null && colLabels.Count == width)
            CheckLabels(colLabels, "Заголовок");
        if (rowLabels == null && !(colLabels != null && colLabels.Count == width))
        {
            for (int i = 0; i < rows.Count; i++)
                names.Add((i + 1).ToString());
        }
        if (colLabels != null && colLabels.Count != width)
            errors.Add($"Заголовок: {colLabels.Count} меток, а числовых столбцов {width} — количества должны совпадать.");

        int n = rows.Count;
        if (n > GraphState.MaxNodes)
            return Fail([$"Слишком много вершин: {n} (максимум {GraphState.MaxNodes})."]);

        // Числа
        var data = new List<List<int>>();
        for (int i = 0; i < rows.Count; i++)
        {
            var rowData = new List<int>();
            for (int j = 0; j < rows[i].Count; j++)
            {
                string t = rows[i][j];
                if (!TryParseCell(t, out double v))
                {
                    errors.Add($"Строка «{names[i]}», столбец {j + 1}: значение «{t}» — ожидалось целое число.");
                    rowData.Add(0);
                    continue;
                }
                int iv = (int)v;
                if (type == "inc")
                {
                    if (iv != 0 && iv != 1 && iv != -1)
                        errors.Add($"Строка «{names[i]}», столбец {j + 1}: значение {iv} — в матрице инцидентности допустимы только 1, −1 и 0.");
                }
                else if (iv < 0)
                {
                    errors.Add($"Строка «{names[i]}», столбец {j + 1}: вес {iv} — вес не может быть отрицательным (0 значит «ребра нет»).");
                }
                else if (iv > GraphState.MaxWeight)
                {
                    errors.Add($"Строка «{names[i]}», столбец {j + 1}: вес {iv} — максимум {GraphState.MaxWeight}.");
                }
                rowData.Add(iv);
            }
            data.Add(rowData);
        }
        if (errors.Count > 0)
            return Fail(errors);

        return type == "adj" ? FinishAdjacency(names, data) : FinishIncidence(names, data);
    }

    /// <summary>Клетка таблицы: целое число (в т.ч. слишком большое для int — читаем как double).</summary>
    private static bool TryParseCell(string t, out double value)
    {
        string s = t.Trim();
        if (!IsInt(s))
        {
            value = 0;
            return false;
        }
        if (int.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out int i))
        {
            value = i;
            return true;
        }
        if (double.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value))
            return true;
        value = 0;
        return false;
    }

    private static MatrixParseResult Fail(List<string> errors) => new(false, errors, [], false, [], []);

    /// <summary>Проверка и сборка графа из матрицы смежности.
    /// Симметричная матрица — неориентированный граф, несимметричная — ориентированный.</summary>
    public static MatrixParseResult FinishAdjacency(List<string> names, List<List<int>> data)
    {
        var errors = new List<string>();
        int n = names.Count;
        if (data.Count != n || data.Any(r => r.Count != n))
        {
            errors.Add($"Матрица смежности должна быть квадратной: сейчас строк {data.Count}, столбцов {(data.Count > 0 ? data[0].Count : 0)}.");
            return new MatrixParseResult(false, errors, [], false, names, []);
        }
        for (int i = 0; i < n; i++)
        {
            if (data[i][i] != 0)
                errors.Add($"На диагонали в вершине «{names[i]}» стоит {data[i][i]} — петля (ребро из вершины в неё же) не поддерживается, диагональ должна быть нулевой.");
        }
        if (errors.Count > 0)
            return new MatrixParseResult(false, errors, [], false, names, []);

        bool symmetric = true;
        for (int i = 0; i < n && symmetric; i++)
            for (int j = i + 1; j < n; j++)
                if (data[i][j] != data[j][i]) { symmetric = false; break; }

        bool directed = !symmetric && n > 1;
        var edges = new List<MatrixEdge>();
        var seen = new HashSet<string>();
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                if (!directed && j <= i) continue; // неориентированный: верхний треугольник
                if (data[i][j] > 0)
                {
                    string key = directed ? i + ">" + j : Math.Min(i, j) + "-" + Math.Max(i, j);
                    if (!seen.Add(key))
                        errors.Add($"Ребро {names[i]}{(directed ? " → " : " — ")}{names[j]} указано больше одного раза — кратные рёбра не поддерживаются.");
                    else
                        edges.Add(new MatrixEdge(i, j, data[i][j]));
                }
            }
        if (errors.Count > 0)
            return new MatrixParseResult(false, errors, [], directed, names, []);
        var warnings = new List<string>();
        if (directed && n > 1)
            warnings.Add("Матрица несимметрична — граф создан как ориентированный.");
        return new MatrixParseResult(true, errors, warnings, directed, names, edges);
    }

    /// <summary>Проверка и сборка графа из матрицы инцидентности.
    /// Веса в инцидентности не передаются — все рёбра получают вес 1.
    /// Матрица должна быть однородной: либо ориентированная (в столбце одна «1»
    /// и одна «−1»), либо неориентированная (в столбце две «1»).</summary>
    public static MatrixParseResult FinishIncidence(List<string> names, List<List<int>> data)
    {
        var errors = new List<string>();
        int n = names.Count;
        int m = data.Count > 0 ? data[0].Count : 0;
        if (m == 0)
            return new MatrixParseResult(false, ["В матрице инцидентности нет ни одного столбца-ребра."], [], false, names, []);
        if (m > GraphState.MaxEdges)
            return new MatrixParseResult(false, [$"Слишком много рёбер: {m} (максимум {GraphState.MaxEdges})."], [], false, names, []);
        if (n < 2)
            return new MatrixParseResult(false, ["Для матрицы инцидентности нужно минимум 2 вершины."], [], false, names, []);
        if (data.Count != n)
            return new MatrixParseResult(false,
                [$"Число строк ({data.Count}) не совпадает с числом вершин ({n}) — каждая вершина должна быть отдельной строкой матрицы."],
                [], false, names, []);

        // Проход 1: есть ли хотя бы одна «−1» — тогда вся матрица трактуется как ориентированная
        bool anyMinus = data.Any(r => r.Contains(-1));

        // Проход 2: проверка каждого столбца по выбранному стилю
        var colPairs = new List<(int A, int B)>();
        for (int c = 0; c < m; c++)
        {
            var ones = new List<int>();
            int minus = -1;
            for (int r = 0; r < n; r++)
            {
                if (data[r][c] == 1) ones.Add(r);
                else if (data[r][c] == -1) minus = r;
            }
            if (anyMinus)
            {
                if (ones.Count == 1 && minus >= 0)
                    colPairs.Add((ones[0], minus));
                else
                    errors.Add($"Столбец e{c + 1}: в ориентированной матрице инцидентности в столбце должна быть ровно одна «1» (исток) и ровно одна «−1» (сток); сейчас: «1» — {ones.Count}, «−1» — {(minus >= 0 ? 1 : 0)}.");
            }
            else
            {
                if (ones.Count == 2)
                    colPairs.Add((ones[0], ones[1]));
                else if (ones.Count < 2)
                    errors.Add($"Столбец e{c + 1}: в неориентированной матрице инцидентности в столбце должно быть ровно две «1» (концы ребра); сейчас — {ones.Count}. Если ребро направленное, пометьте исток «1», а сток «−1».");
                else
                    errors.Add($"Столбец e{c + 1}: в неориентированной матрице инцидентности в столбце должно быть ровно две «1»; сейчас — {ones.Count}.");
            }
        }
        if (errors.Count > 0)
            return new MatrixParseResult(false, errors, [], anyMinus, names, []);

        bool directed = anyMinus;
        var seen = new HashSet<string>();
        for (int c = 0; c < m; c++)
        {
            (int a, int b) = colPairs[c];
            if (a == b)
            {
                errors.Add($"Столбец e{c + 1}: обе «1» в одной строке — петли не поддерживаются.");
                continue;
            }
            string key = directed ? a + ">" + b : Math.Min(a, b) + "-" + Math.Max(a, b);
            if (!seen.Add(key))
                errors.Add($"Столбец e{c + 1} повторяет другое ребро между теми же вершинами — кратные рёбра не поддерживаются.");
        }
        if (errors.Count > 0)
            return new MatrixParseResult(false, errors, [], directed, names, []);

        var edges = colPairs.Select(p => new MatrixEdge(p.A, p.B, 1)).ToList();
        var warnings = new List<string>
        {
            "Веса в матрице инцидентности не задаются — все рёбра получили вес 1; измените их щелчком по ребру в редакторе."
        };
        return new MatrixParseResult(true, errors, warnings, directed, names, edges);
    }

    // ---------- построение матриц из модели ----------

    /// <summary>Матрица смежности текущего графа: 0 — ребра нет, остальное — вес.</summary>
    public static AdjMatrix BuildAdjacency(GraphState g)
    {
        var idx = g.Nodes.Select((n, i) => (n.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var names = g.Nodes.Select(n => n.Name).ToList();
        var data = names.Select(_ => new int[names.Count].ToList()).ToList();
        foreach (var e in g.Edges)
        {
            int i = idx[e.From];
            int j = idx[e.To];
            data[i][j] = e.W;
            if (!g.Directed) data[j][i] = e.W;
        }
        return new AdjMatrix(names, names, data);
    }

    /// <summary>Метка ребра для матрицы инцидентности и легенды: «A→B (5)» или «A–B (5)».</summary>
    public static string EdgeLabel(GraphState g, GraphEdge e)
    {
        var a = g.NodeById(e.From)!;
        var b = g.NodeById(e.To)!;
        return (g.Directed ? a.Name + "→" + b.Name : a.Name + "–" + b.Name) + " (" + e.W + ")";
    }

    /// <summary>Матрица инцидентности: 1 — ребро выходит из вершины, −1 — входит (для ориентированного).</summary>
    public static IncMatrix BuildIncidence(GraphState g)
    {
        var idx = g.Nodes.Select((n, i) => (n.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var names = g.Nodes.Select(n => n.Name).ToList();
        var data = names.Select(_ => new int[g.Edges.Count].ToList()).ToList();
        var cols = new List<string>();
        var legend = new List<string>();
        for (int k = 0; k < g.Edges.Count; k++)
        {
            var e = g.Edges[k];
            int i = idx[e.From];
            int j = idx[e.To];
            cols.Add("e" + (k + 1));
            legend.Add("e" + (k + 1) + " = " + EdgeLabel(g, e));
            if (g.Directed) { data[i][k] = 1; data[j][k] = -1; }
            else { data[i][k] = 1; data[j][k] = 1; }
        }
        return new IncMatrix(names, cols, legend, data);
    }

    // ---------- текстовые и CSV-представления ----------

    private static string QuoteIfSpace(string s) => Regex.IsMatch(s, @"\s") ? "\"" + s + "\"" : s;

    /// <summary>Текущий граф в виде текста матрицы смежности — для редактирования в поле ввода.</summary>
    public static string ToMatrixText(GraphState g)
    {
        var m = BuildAdjacency(g);
        if (m.Rows.Count == 0)
            return string.Empty;
        var lines = new List<string> { string.Join(" ", m.Cols.Select(QuoteIfSpace)) };
        for (int i = 0; i < m.Rows.Count; i++)
            lines.Add(QuoteIfSpace(m.Rows[i]) + " " + string.Join(" ", m.Data[i]));
        return string.Join("\n", lines);
    }

    private static string CsvField(string s) =>
        Regex.IsMatch(s, "[\";\n]") ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    /// <summary>Матрица смежности в CSV (разделитель «;», метки вершин в шапке).</summary>
    public static string ToAdjCsv(GraphState g)
    {
        var m = BuildAdjacency(g);
        var sb = new StringBuilder();
        sb.Append(string.Join(";", new[] { string.Empty }.Concat(m.Cols.Select(CsvField))));
        sb.Append("\r\n");
        for (int i = 0; i < m.Rows.Count; i++)
        {
            sb.Append(string.Join(";", new[] { CsvField(m.Rows[i]) }.Concat(m.Data[i].Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Матрица инцидентности в CSV.</summary>
    public static string ToIncCsv(GraphState g)
    {
        var m = BuildIncidence(g);
        var sb = new StringBuilder();
        sb.Append(string.Join(";", new[] { string.Empty }.Concat(m.Cols)));
        sb.Append("\r\n");
        for (int i = 0; i < m.Rows.Count; i++)
        {
            sb.Append(string.Join(";", new[] { CsvField(m.Rows[i]) }.Concat(m.Data[i].Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Автоопределение типа: сначала смежность, затем инцидентность.
    /// Если не распознан ни один формат — объединённый список ошибок.</summary>
    public static (MatrixParseResult Result, string Type) DetectAndParse(string text)
    {
        var adj = ParseMatrixInput(text, "adj");
        if (adj.Ok)
            return (adj, "adj");
        var inc = ParseMatrixInput(text, "inc");
        if (inc.Ok)
            return (inc, "inc");
        var combined = new List<string>
        {
            "Как матрица смежности:",
        };
        combined.AddRange(adj.Errors.Select(e => "  " + e));
        combined.Add("Как матрица инцидентности:");
        combined.AddRange(inc.Errors.Select(e => "  " + e));
        return (new MatrixParseResult(false, combined, [], false, [], []), "adj");
    }

    /// <summary>Раскладка «по кругу» для графа, построенного из матрицы (координат в тексте нет).</summary>
    public static (double X, double Y) CircleLayout(int i, int n)
    {
        double cx = 500, cy = 305;
        double r = n <= 2 ? 150 : Math.Min(245, 120 + n * 16);
        double ang = -Math.PI / 2 + 2 * Math.PI * i / n;
        return (cx + r * Math.Cos(ang), cy + r * Math.Sin(ang));
    }

    /// <summary>Собрать состояние графа по результату разбора матрицы (с раскладкой по кругу).</summary>
    public static GraphState BuildGraph(MatrixParseResult res)
    {
        var g = new GraphState { Directed = res.Directed };
        var points = res.Names.Select((_, i) => CircleLayout(i, res.Names.Count)).ToList();
        for (int i = 0; i < res.Names.Count; i++)
        {
            var (x, y) = points[i];
            g.AddNode(res.Names[i], x, y);
        }
        foreach (var e in res.Edges)
            g.AddEdge(g.Nodes[e.From].Id, g.Nodes[e.To].Id, e.W);
        return g;
    }
}
