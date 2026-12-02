using Godot;
using System.Collections.Generic;

[GlobalClass]
public partial class Dungeon : RefCounted
{
    public int W = 48, H = 30;
    public bool[,] Wall;
    public Vector2I Start, Stairs;
    public List<Rect2I> Rooms = new();
    private RandomNumberGenerator _rng = new();

    public void Generate(ulong seed)
    {
        _rng.Seed = seed;
        Wall = new bool[W, H];
        for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) Wall[x, y] = true;
        Rooms.Clear();
        for (int i = 0; i < 16; i++)
        {
            int w = _rng.RandiRange(4, 8), h = _rng.RandiRange(3, 6);
            int x = _rng.RandiRange(1, W - w - 2), y = _rng.RandiRange(1, H - h - 2);
            var r = new Rect2I(x, y, w, h);
            bool ok = true;
            foreach (var o in Rooms) if (r.Intersects(o.Grow(1))) { ok = false; break; }
            if (!ok) continue;
            Rooms.Add(r);
            for (int cx = x; cx < x + w; cx++) for (int cy = y; cy < y + h; cy++) Wall[cx, cy] = false;
            if (Rooms.Count > 1) Carve(Rooms[Rooms.Count - 2].GetCenter(), r.GetCenter());
        }
        if (Rooms.Count == 0) { Rooms.Add(new Rect2I(2, 2, 6, 5)); for (int cx = 2; cx < 8; cx++) for (int cy = 2; cy < 7; cy++) Wall[cx, cy] = false; }
        Start = Rooms[0].GetCenter();
        Stairs = Rooms[Rooms.Count - 1].GetCenter();
        if (Stairs == Start) { Stairs = Start + new Vector2I(2, 0); Wall[Stairs.X, Stairs.Y] = false; }
    }

    private void Carve(Vector2I a, Vector2I b)
    {
        var p = a;
        while (p.X != b.X) { Wall[p.X, p.Y] = false; p.X += p.X < b.X ? 1 : -1; }
        while (p.Y != b.Y) { Wall[p.X, p.Y] = false; p.Y += p.Y < b.Y ? 1 : -1; }
        Wall[b.X, b.Y] = false;
    }

    public bool IsWall(int x, int y) => x < 0 || y < 0 || x >= W || y >= H || Wall[x, y];
    public bool IsFloor(int x, int y) => !IsWall(x, y);

    public Godot.Collections.Array<Vector2I> FloodFill(Vector2I from)
    {
        var seen = new HashSet<Vector2I>(); var q = new Queue<Vector2I>();
        q.Enqueue(from); seen.Add(from);
        var res = new Godot.Collections.Array<Vector2I>();
        while (q.Count > 0)
        {
            var c = q.Dequeue(); res.Add(c);
            foreach (var d in new[] { new Vector2I(1, 0), new Vector2I(-1, 0), new Vector2I(0, 1), new Vector2I(0, -1) })
            { var n = c + d; if (IsFloor(n.X, n.Y) && seen.Add(n)) q.Enqueue(n); }
        }
        return res;
    }

    public Godot.Collections.Array<Vector2I> Fov(Vector2I from, int radius)
    {
        var vis = new Godot.Collections.Array<Vector2I>();
        for (int y = from.Y - radius; y <= from.Y + radius; y++)
            for (int x = from.X - radius; x <= from.X + radius; x++)
            {
                if ((x - from.X) * (x - from.X) + (y - from.Y) * (y - from.Y) > radius * radius) continue;
                var line = Line(from, new Vector2I(x, y));
                bool ok = true;
                for (int i = 1; i < line.Count - 1; i++) if (IsWall(line[i].X, line[i].Y)) { ok = false; break; }
                if (ok) vis.Add(new Vector2I(x, y));
            }
        return vis;
    }

    private static List<Vector2I> Line(Vector2I a, Vector2I b)
    {
        var pts = new List<Vector2I>();
        int dx = Mathf.Abs(b.X - a.X), dy = Mathf.Abs(b.Y - a.Y);
        int sx = a.X < b.X ? 1 : -1, sy = a.Y < b.Y ? 1 : -1, err = dx - dy;
        var p = a;
        while (true)
        {
            pts.Add(p);
            if (p == b) break;
            int e2 = 2 * err;
            if (e2 > -dy) { err -= dy; p.X += sx; }
            if (e2 < dx) { err += dx; p.Y += sy; }
        }
        return pts;
    }
}