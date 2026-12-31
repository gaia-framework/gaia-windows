using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public readonly record struct WorkflowPoint(double X, double Y);

public readonly record struct WorkflowCardBounds(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;

    public bool ContainsInterior(WorkflowPoint point) =>
        point.X > X && point.X < Right && point.Y > Y && point.Y < Bottom;

    public WorkflowCardBounds Inflate(double amount) => new(X - amount, Y - amount, Width + 2 * amount, Height + 2 * amount);
}

public static class WorkflowDiagramLayout
{
    public const double CardWidth = 224;
    public const double PortSpacing = 28;
    public const double HeaderHeight = 63;
    private const double CoordinateTolerance = 0.0001;

    public static bool SameCoordinate(double first, double second) => Math.Abs(first - second) < CoordinateTolerance;

    public static double PortY(int index) => HeaderHeight + 15 + index * PortSpacing;

    public static double CardHeight(int outcomes) => outcomes == 0 ? HeaderHeight + 10 : HeaderHeight + outcomes * PortSpacing + 9;

    public static double CardHeaderHeight(int outcomes) => outcomes == 0 ? CardHeight(outcomes) : HeaderHeight;

    public static Dictionary<string, WorkflowPoint> Arrange(JsonObject graph)
    {
        var nodes = (graph["nodes"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(node => node["id"]?.ToString()).OfType<string>().Distinct().ToArray();
        var degrees = nodes.ToDictionary(id => id, _ => 0);
        var next = nodes.ToDictionary(id => id, _ => new List<string>());
        foreach (var edge in (graph["edges"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (edge["from"]?.ToString() is not { } from || edge["to"]?.ToString() is not { } to ||
                !degrees.ContainsKey(to) || !next.TryGetValue(from, out var children) || children.Contains(to)) continue;
            children.Add(to);
            degrees[to]++;
        }

        var levels = new Dictionary<string, int>();
        var queue = new Queue<string>();
        var entry = graph["entry"]?.ToString();
        foreach (var id in nodes.OrderByDescending(id => id == entry))
            if (degrees[id] == 0) queue.Enqueue(id);
        var order = new List<string>(nodes.Length);
        while (queue.TryDequeue(out var id))
        {
            order.Add(id);
            foreach (var child in next[id])
            {
                levels[child] = Math.Max(levels.GetValueOrDefault(child), levels.GetValueOrDefault(id) + 1);
                if (--degrees[child] == 0) queue.Enqueue(child);
            }
        }

        order.AddRange(nodes.Except(order));
        return PositionColumns(order, levels);
    }

    private static Dictionary<string, WorkflowPoint> PositionColumns(List<string> order, Dictionary<string, int> levels)
    {
        var columns = order.GroupBy(id => levels.GetValueOrDefault(id)).ToArray();
        var tallest = columns.Select(column => column.Count()).DefaultIfEmpty().Max();
        var positions = new Dictionary<string, WorkflowPoint>();
        foreach (var column in columns)
        {
            var row = (tallest - column.Count()) / 2.0;
            foreach (var id in column)
                positions[id] = new(48 + column.Key * 348, 50 + row++ * 206);
        }
        return positions;
    }
}

/// <summary>Routes orthogonal connectors through the clear corridors between native step cards.</summary>
public sealed class WorkflowWireRouter(IReadOnlyList<WorkflowCardBounds> cards)
{
    private const double Clearance = 12;
    private readonly WorkflowCardBounds[] cardBounds = cards.ToArray();
    private readonly WorkflowCardBounds[] obstacles = cards.Select(card => card.Inflate(Clearance)).ToArray();

    public static IReadOnlyList<WorkflowPoint> Route(WorkflowPoint output, WorkflowPoint input, IReadOnlyList<WorkflowCardBounds> cards, int lane = 0) =>
        new WorkflowWireRouter(cards).Route(output, input, lane);

    public IReadOnlyList<WorkflowPoint> Route(WorkflowPoint output, WorkflowPoint input, int lane = 0)
    {
        var route = FindPath(output, input, Clearance + 6 + 4 * lane, obstacles);
        return route.Count > 0 ? route : FindPath(output, input, 0, cardBounds);
    }

    private List<WorkflowPoint> FindPath(
        WorkflowPoint output, WorkflowPoint input, double offset, WorkflowCardBounds[] barriers)
    {
        var start = output with { X = output.X + offset };
        var end = input with { X = input.X - offset };
        if (offset > 0 && cardBounds.Any(card => Intersects(output, start, card) || Intersects(end, input, card)))
            return [];

        var middle = (start.X + end.X) / 2;
        WorkflowPoint[] direct = [start, new(middle, start.Y), new(middle, end.Y), end];
        if (start.X <= end.X && Clear(direct, barriers))
            return Simplify([output, .. direct, input]);

        if (barriers.Any(rect => rect.ContainsInterior(start) || rect.ContainsInterior(end))) return [];
        var path = Search(start, end, barriers);
        // When two saved cards physically overlap there may be no exit from a port.
        // Keep the unrouteable connection out of card text until the cards are moved.
        return path.Count == 0 ? [] : Simplify([output, .. path, input]);
    }

    private readonly record struct Cell(int X, int Y, bool Horizontal);

    private static List<WorkflowPoint> Search(WorkflowPoint start, WorkflowPoint end, WorkflowCardBounds[] obstacles)
    {
        var xs = obstacles.SelectMany(r => new[] { r.X, r.Right }).Append(start.X).Append(end.X).Distinct().Order().ToArray();
        var ys = obstacles.SelectMany(r => new[] { r.Y, r.Bottom }).Append(start.Y).Append(end.Y).Distinct().Order().ToArray();
        var first = new Cell(Array.BinarySearch(xs, start.X), Array.BinarySearch(ys, start.Y), true);
        var open = new PriorityQueue<Cell, double>();
        var parent = new Dictionary<Cell, Cell>();
        var costs = new Dictionary<Cell, double> { [first] = 0 };
        open.Enqueue(first, 0);
        while (open.TryDequeue(out var cell, out _))
        {
            var position = new WorkflowPoint(xs[cell.X], ys[cell.Y]);
            if (position == end) return Reconstruct(cell, parent, xs, ys);
            foreach (var next in Neighbors(cell, xs.Length, ys.Length))
            {
                var destination = new WorkflowPoint(xs[next.X], ys[next.Y]);
                if (obstacles.Any(rect => Intersects(position, destination, rect))) continue;
                var cost = costs[cell] + Distance(position, destination) + (cell.Horizontal == next.Horizontal ? 0 : 14);
                if (costs.TryGetValue(next, out var known) && known <= cost) continue;
                costs[next] = cost;
                parent[next] = cell;
                open.Enqueue(next, cost + Distance(destination, end));
            }
        }
        return [];
    }

    private static IEnumerable<Cell> Neighbors(Cell cell, int width, int height)
    {
        if (cell.X + 1 < width) yield return new(cell.X + 1, cell.Y, true);
        if (cell.X > 0) yield return new(cell.X - 1, cell.Y, true);
        if (cell.Y > 0) yield return new(cell.X, cell.Y - 1, false);
        if (cell.Y + 1 < height) yield return new(cell.X, cell.Y + 1, false);
    }

    private static List<WorkflowPoint> Reconstruct(Cell cell, Dictionary<Cell, Cell> parent, double[] xs, double[] ys)
    {
        var path = new List<WorkflowPoint>();
        while (true)
        {
            path.Add(new(xs[cell.X], ys[cell.Y]));
            if (!parent.TryGetValue(cell, out cell)) break;
        }
        path.Reverse();
        return path;
    }

    private static bool Clear(WorkflowPoint[] route, WorkflowCardBounds[] obstacles)
    {
        for (var i = 1; i < route.Length; i++)
            if (obstacles.Any(rect => Intersects(route[i - 1], route[i], rect))) return false;
        return true;
    }

    public static bool Intersects(WorkflowPoint a, WorkflowPoint b, WorkflowCardBounds rect) =>
        WorkflowDiagramLayout.SameCoordinate(a.X, b.X)
            ? a.X > rect.X && a.X < rect.Right && Math.Max(a.Y, b.Y) > rect.Y && Math.Min(a.Y, b.Y) < rect.Bottom
            : a.Y > rect.Y && a.Y < rect.Bottom && Math.Max(a.X, b.X) > rect.X && Math.Min(a.X, b.X) < rect.Right;

    private static double Distance(WorkflowPoint a, WorkflowPoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    private static List<WorkflowPoint> Simplify(List<WorkflowPoint> points)
    {
        var result = new List<WorkflowPoint>();
        foreach (var point in points)
        {
            if (result.Count > 0 && result[^1] == point) continue;
            if (result.Count > 1 && ((WorkflowDiagramLayout.SameCoordinate(result[^2].X, point.X) && WorkflowDiagramLayout.SameCoordinate(result[^1].X, point.X)) ||
                (WorkflowDiagramLayout.SameCoordinate(result[^2].Y, point.Y) && WorkflowDiagramLayout.SameCoordinate(result[^1].Y, point.Y)))) result.RemoveAt(result.Count - 1);
            result.Add(point);
        }
        return result;
    }
}
