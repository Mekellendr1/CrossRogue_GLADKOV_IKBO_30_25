using Godot;
using System.Collections.Generic;
using System.Text.Json;

public class MobDef { public string name { get; set; } public string glyph { get; set; } public string color { get; set; } public int hp { get; set; } public int atk { get; set; } }
public class ItemDef { public string name { get; set; } public string glyph { get; set; } public string color { get; set; } public string effect { get; set; } public int value { get; set; } }

public partial class Game : Node2D
{
	private enum State { Menu, Play, Dead, Win }
	private State _state = State.Menu;
	private const int Cell = 30, MaxDepth = 5;
	private Dungeon _d = new();
	private Vector2I _player;
	private int _hp = 20, _maxHp = 20, _atk = 3, _depth = 1, _kills = 0, _potions = 0;
	private ulong _seed;
	private HashSet<Vector2I> _vis = new(), _seen = new();
	private List<Mob> _mobs = new();
	private Dictionary<Vector2I, Item> _items = new();
	private List<string> _log = new();
	private List<MobDef> _mobDefs = new();
	private List<ItemDef> _itemDefs = new();
	private AStarGrid2D _astar = new();
	private Font _font;
	private AudioStreamPlayer _sfx;
	private Label _hud, _logLabel;
	private RandomNumberGenerator _rng = new();
	private Texture2D _sheet;
	private readonly Dictionary<string, AtlasTexture> _tex = new();
	private bool _debugSheet;
	private Vector2 _mouse;
	private class Mob { public Vector2I Pos; public MobDef Def; public int Hp; }
	private class Item { public ItemDef Def; }
	private class TileRect { public int x { get; set; } public int y { get; set; } public int w { get; set; } public int h { get; set; } }

	public override void _Ready()
	{
		GetViewport().SizeChanged += () => QueueRedraw();
		GetWindow().Title = "CrossRogue";
		_d.W = 34;
		_d.H = 21;
		_font = FindFont();
		_sfx = new AudioStreamPlayer();
		AddChild(_sfx);
		_hud = new Label { Position = new Vector2(12, 8) };
		_hud.AddThemeFontSizeOverride("font_size", 18);
		_hud.AddThemeColorOverride("font_color", Colors.White);
		_hud.AddThemeFontOverride("font", _font);
		AddChild(_hud);
		_logLabel = new Label { Position = new Vector2(12, 676) };
		_logLabel.AddThemeFontSizeOverride("font_size", 15);
		_logLabel.AddThemeColorOverride("font_color", new Color("9aa9c9"));
		_logLabel.AddThemeFontOverride("font", _font);
		AddChild(_logLabel);
		_mobDefs = JsonSerializer.Deserialize<List<MobDef>>(FileAccess.GetFileAsString("res://data/mobs.json"));
		_itemDefs = JsonSerializer.Deserialize<List<ItemDef>>(FileAccess.GetFileAsString("res://data/items.json"));
		LoadTiles();
		QueueRedraw();
	}

	private Font FindFont()
	{
		var dirs = new Queue<string>();
		dirs.Enqueue("res://assets/fonts");
		while (dirs.Count > 0)
		{
			var dirPath = dirs.Dequeue();
			var d = DirAccess.Open(dirPath);
			if (d == null)
				continue;
			d.ListDirBegin();
			string name;
			while ((name = d.GetNext()) != "")
			{
				if (name == "." || name == "..")
					continue;
				var fullPath = dirPath.TrimEnd('/') + "/" + name;
				if (d.CurrentIsDir())
					dirs.Enqueue(fullPath);
				else if (name.EndsWith(".ttf", System.StringComparison.OrdinalIgnoreCase)
					  || name.EndsWith(".otf", System.StringComparison.OrdinalIgnoreCase)
					  || name.EndsWith(".woff", System.StringComparison.OrdinalIgnoreCase))
					return GD.Load<Font>(fullPath);
			}
			d.ListDirEnd();
		}
		return ThemeDB.FallbackFont;
	}

	private void LoadTiles()
	{
		var sheetPath = "res://assets/tiles/1bit/Tilesheet/colored-transparent.png";
		var mapPath = "res://data/tiles.json";
		if (!ResourceLoader.Exists(sheetPath) || !ResourceLoader.Exists(mapPath))
			return;
		_sheet = GD.Load<Texture2D>(sheetPath);
		var map = JsonSerializer.Deserialize<Dictionary<string, TileRect>>(FileAccess.GetFileAsString(mapPath));
		foreach (var kv in map)
			if (kv.Value.w > 0 && kv.Value.h > 0)
				_tex[kv.Key] = new AtlasTexture { Atlas = _sheet, Region = new Rect2(kv.Value.x, kv.Value.y, kv.Value.w, kv.Value.h) };
	}

	private static string MobKey(string name) => name switch
	{
		"крыса" => "rat",
		"гоблин" => "goblin",
		"орк" => "orc",
		"скелет" => "skeleton",
		_ => name
	};

	private int HealValue() => _itemDefs.Find(d => d.effect == "heal")?.value ?? 6;

	private void Sprite(string key, Vector2I cell, Vector2 off)
	{
		if (_sheet == null || !_tex.TryGetValue(key, out var t))
			return;
		DrawTextureRect(t, new Rect2(off + new Vector2(cell.X * Cell, cell.Y * Cell), new Vector2(Cell, Cell)), false);
	}

	private void NewRun(ulong seed)
	{
		_seed = seed;
		_depth = 1;
		_hp = _maxHp;
		_atk = 3;
		_kills = 0;
		_potions = 0;
		_log.Clear();
		NextFloor();
		_state = State.Play;
		Log("Добро пожаловать в CrossRogue. дойди до лестницы > на 5 этаже.");
	}

	private void NextFloor()
	{
		_d.Generate(_seed + (ulong)_depth * 7919);
		_player = _d.Start;
		_mobs.Clear();
		_items.Clear();
		_seen.Clear();
		_rng.Seed = _seed + (ulong)_depth * 104729;
		_astar = new AStarGrid2D
		{
			Region = new Rect2I(0, 0, _d.W, _d.H),
			DiagonalMode = AStarGrid2D.DiagonalModeEnum.Never
		};
		_astar.Update();
		for (int x = 0; x < _d.W; x++)
			for (int y = 0; y < _d.H; y++)
				_astar.SetPointSolid(new Vector2I(x, y), _d.IsWall(x, y));
		var floors = new List<Vector2I>();
		for (int x = 0; x < _d.W; x++)
			for (int y = 0; y < _d.H; y++)
				if (_d.IsFloor(x, y))
					floors.Add(new Vector2I(x, y));
		for (int i = 0; i < 4 + _depth * 2; i++)
		{
			var p = floors[_rng.RandiRange(0, floors.Count - 1)];
			if (p == _player || p == _d.Stairs || MobAt(p) != null)
				continue;
			var def = _mobDefs[_rng.RandiRange(0, _mobDefs.Count - 1)];
			_mobs.Add(new Mob { Pos = p, Def = def, Hp = def.hp + _depth });
		}
		for (int i = 0; i < 4; i++)
		{
			var p = floors[_rng.RandiRange(0, floors.Count - 1)];
			if (p == _player || _items.ContainsKey(p))
				continue;
			_items[p] = new Item { Def = _itemDefs[_rng.RandiRange(0, _itemDefs.Count - 1)] };
		}
		UpdateFov();
	}

	public override void _Input(InputEvent @event)
	{
		if (@event is InputEventMouse m)
		{
			_mouse = m.Position;
			if (_debugSheet)
				QueueRedraw();
		}
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (@event is not InputEventKey k || !k.Pressed || k.Echo)
			return;
		if (k.Keycode == Key.F1 && _sheet != null)
		{
			_debugSheet = !_debugSheet;
			QueueRedraw();
			return;
		}
		if (k.Keycode == Key.F11)
		{
			var w = GetWindow();
			w.Mode = w.Mode == Window.ModeEnum.Fullscreen ? Window.ModeEnum.Windowed : Window.ModeEnum.Fullscreen;
			return;
		}
		if (_state == State.Menu)
		{
			if (k.Keycode == Key.Enter)
				NewRun((ulong)Time.GetTicksMsec());
			QueueRedraw();
			return;
		}
		if (_state == State.Dead || _state == State.Win)
		{
			if (k.Keycode == Key.R)
				NewRun((ulong)Time.GetTicksMsec());
			if (k.Keycode == Key.Escape)
				_state = State.Menu;
			QueueRedraw();
			return;
		}
		if (k.Keycode == Key.Escape)
		{
			_state = State.Menu;
			QueueRedraw();
			return;
		}
		if (k.Keycode == Key.Space)
		{
			MobsTurn();
			UpdateFov();
			return;
		}
		if (k.Keycode == Key.H)
		{
			if (_potions <= 0)
				Log("Зелий нет.");
			else if (_hp >= _maxHp)
				Log("HP уже полное.");
			else
			{
				_potions--;
				var v = HealValue();
				_hp = Mathf.Min(_maxHp, _hp + v);
				Log($"Выпито зелье: +{v} HP. Осталось {_potions}.");
				Play("pickup");
				MobsTurn();
				UpdateFov();
			}
			return;
		}
		Vector2I dir = k.Keycode switch
		{
			Key.Up or Key.W => new Vector2I(0, -1),
			Key.Down or Key.S => new Vector2I(0, 1),
			Key.Left or Key.A => new Vector2I(-1, 0),
			Key.Right or Key.D => new Vector2I(1, 0),
			_ => Vector2I.Zero
		};
		if (dir == Vector2I.Zero)
			return;
		var target = _player + dir;
		var mob = MobAt(target);
		if (mob != null)
		{
			mob.Hp -= _atk;
			Log($"Ты бьёшь: {mob.Def.name} -{_atk} HP.");
			Play("hit");
			if (mob.Hp <= 0)
			{
				_mobs.Remove(mob);
				_kills++;
				Log($"{mob.Def.name} погиб.");
			}
		}
		else if (_d.IsFloor(target.X, target.Y))
		{
			_player = target;
			if (_items.TryGetValue(target, out var it))
			{
				_items.Remove(target);
				if (it.Def.effect == "heal")
				{
					if (_potions >= 3)
						Log("Сумка полна: зелье осталось лежать.");
					else
					{
						_potions++;
						Log($"Подобрано зелье: {_potions}/3 (H — выпить).");
						Play("pickup");
					}
				}
				else
				{
					_atk += it.Def.value;
					Log($"Меч: атака +{it.Def.value}.");
					Play("pickup");
				}
			}
			if (target == _d.Stairs)
			{
				if (_depth >= MaxDepth)
				{
					_state = State.Win;
					QueueRedraw();
					return;
				}
				_depth++;
				NextFloor();
				Log($"Этаж {_depth}.");
				return;
			}
		}
		MobsTurn();
		UpdateFov();
	}

	private void MobsTurn()
	{
		foreach (var m in _mobs.ToArray())
		{
			int dist = Mathf.Abs(m.Pos.X - _player.X) + Mathf.Abs(m.Pos.Y - _player.Y);
			if (dist == 1)
			{
				_hp -= m.Def.atk;
				Log($"{m.Def.name} бьёт тебя: -{m.Def.atk} HP.");
				Play("hit");
				if (_hp <= 0)
				{
					_state = State.Dead;
					Play("death");
					Log("Ты погиб...");
					return;
				}
				continue;
			}
			if (!_vis.Contains(m.Pos))
				continue;
			var path = _astar.GetIdPath(m.Pos, _player);
			if (path.Count < 2)
				continue;
			var step = path[1];
			if (step == _player || MobAt(step) != null)
				continue;
			m.Pos = step;
		}
	}

	private Mob MobAt(Vector2I p) => _mobs.Find(m => m.Pos == p);

	private void UpdateFov()
	{
		_vis = new HashSet<Vector2I>(_d.Fov(_player, 8));
		foreach (var p in _vis)
			_seen.Add(p);
		_hud.Text = $"HP {_hp}/{_maxHp}   Атака {_atk}   Зелья {_potions}/3 [H]   Этаж {_depth}/{MaxDepth}   Убито {_kills}   Seed {_seed}";
		QueueRedraw();
	}

	private void Log(string s)
	{
		_log.Add(s);
		if (_log.Count > 4)
			_log.RemoveAt(0);
		_logLabel.Text = string.Join("\n", _log);
	}

	private void Play(string n)
	{
		var p = $"res://assets/audio/{n}.ogg";
		if (ResourceLoader.Exists(p))
		{
			_sfx.Stream = GD.Load<AudioStream>(p);
			_sfx.Play();
		}
	}

	public override void _Draw()
	{
		var vp = GetViewportRect().Size;
		DrawRect(new Rect2(Vector2.Zero, vp), new Color("0b0d12"));
		if (_debugSheet && _sheet != null)
		{
			DrawSheetDebug(vp);
			return;
		}
		if (_state == State.Menu)
		{
			Centered("CROSSROGUE", 300, 44, new Color("e8c15a"));
			Centered("кроссплатформенный roguelike", 350, 20, Colors.White);
			Centered("Enter — начать игру", 400, 20, new Color("9aa9c9"));
			Centered("WASD/стрелки — ход и атака, Space — ждать, H — зелье, F11 — фуллскрин", 430, 16, new Color("9aa9c9"));
			return;
		}
		var off = new Vector2((vp.X - _d.W * Cell) / 2f, 40);
		for (int y = 0; y < _d.H; y++)
			for (int x = 0; x < _d.W; x++)
			{
				var p = new Vector2I(x, y);
				if (!_seen.Contains(p))
					continue;
				bool vis = _vis.Contains(p);
				var c = _d.IsWall(x, y) ? new Color("3a4152") : new Color("171a22");
				if (!vis)
					c = c.Darkened(0.55f);
				DrawRect(new Rect2(off + new Vector2(x * Cell, y * Cell), new Vector2(Cell - 1, Cell - 1)), c);
				if (vis)
					Sprite(_d.IsWall(x, y) ? "wall" : "floor", p, off);
			}
		foreach (var kv in _items)
			if (_vis.Contains(kv.Key))
			{
				var ik = kv.Value.Def.effect == "heal" ? "potion" : "sword";
				if (_tex.ContainsKey(ik))
					Sprite(ik, kv.Key, off);
				else
					Glyph(kv.Key, kv.Value.Def.glyph, kv.Value.Def.color, off);
			}
		if (_seen.Contains(_d.Stairs))
		{
			if (_tex.ContainsKey("stairs"))
				Sprite("stairs", _d.Stairs, off);
			else
				Glyph(_d.Stairs, ">", _vis.Contains(_d.Stairs) ? "7fd67f" : "3f6b3f", off);
		}
		foreach (var m in _mobs)
			if (_vis.Contains(m.Pos))
			{
				var mk = MobKey(m.Def.name);
				if (_tex.ContainsKey(mk))
					Sprite(mk, m.Pos, off);
				else
					Glyph(m.Pos, m.Def.glyph, m.Def.color, off);
			}
		if (_tex.ContainsKey("player"))
			Sprite("player", _player, off);
		else
			Glyph(_player, "@", "ffd75e", off);
		if (_state == State.Dead || _state == State.Win)
		{
			DrawRect(new Rect2(0, 250, vp.X, 180), new Color(0, 0, 0, 0.78f));
			Centered(_state == State.Dead ? "ТЫ ПОГИБ" : "ПОБЕДА: 5 ЭТАЖЕЙ ПРОЙДЕНЫ", 300, 36, _state == State.Dead ? new Color("e05a5a") : new Color("7fd67f"));
			Centered($"Этаж {_depth}, убито врагов: {_kills}, seed {_seed}", 350, 20, Colors.White);
			Centered("R — новый забег, Esc — меню", 385, 18, new Color("9aa9c9"));
		}
	}

	private void DrawSheetDebug(Vector2 vp)
	{
		float s = Mathf.Min(vp.X / _sheet.GetWidth(), vp.Y / _sheet.GetHeight());
		var off = (vp - new Vector2(_sheet.GetWidth(), _sheet.GetHeight()) * s) / 2f;
		DrawTextureRect(_sheet, new Rect2(off, new Vector2(_sheet.GetWidth(), _sheet.GetHeight()) * s), false);
		DrawLine(new Vector2(_mouse.X, 0), new Vector2(_mouse.X, vp.Y), Colors.Red);
		DrawLine(new Vector2(0, _mouse.Y), new Vector2(vp.X, _mouse.Y), Colors.Red);
		var sp = (_mouse - off) / s;
		DrawString(_font, new Vector2(10, 24), $"x={(int)sp.X}  y={(int)sp.Y}   F1 — выйти", HorizontalAlignment.Left, -1, 18, Colors.Yellow);
	}

	private void Glyph(Vector2I c, string g, string col, Vector2 off)
		=> DrawChar(_font, off + new Vector2(c.X * Cell + 6, c.Y * Cell + 22), g, 22, new Color(col));

	private void Centered(string t, float y, int size, Color c)
	{
		float w = _font.GetStringSize(t, HorizontalAlignment.Left, -1, size).X;
		DrawString(_font, new Vector2((GetViewportRect().Size.X - w) / 2, y), t, HorizontalAlignment.Left, -1, size, c);
	}
}
