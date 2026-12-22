using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

public class MobDef { public string name { get; set; } public string glyph { get; set; } public string color { get; set; } public int hp { get; set; } public int atk { get; set; } }
public class ItemDef { public string name { get; set; } public string glyph { get; set; } public string color { get; set; } public string effect { get; set; } public int value { get; set; } }

public partial class Game : Node2D
{
	private enum State { Menu, Play, Dead, Win }
	private State _state = State.Menu;
	private const int Cell = 30, MaxDepth = 5;
	private const int PriceBomb = 10, PriceArmor = 15, PricePotion = 8;
	private Dungeon _d = new();
	private Vector2I _player;
	private Vector2 _playerVis;
	private int _hp = 20, _maxHp = 20, _atk = 3, _depth = 1, _kills = 0, _potions = 0;
	private int _gold, _bombCount, _armor, _swords;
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
	private bool _demoSeed;
	private LineEdit _seedInput;
	private bool _showLog;
	private bool _warnedLow;
	private bool _shopOpen;
	private bool _hasShopRoom;
	private Rect2I _shopRoom;
	private Vector2I _merchant = new(-1, -1);
	private Vector2 _mouse;
	private float _shakeT;
	private float _floorFade = 1f;
	private float _playerHurtT;
	private int _rollCd;
	private Vector2I _lastDir = new(0, 1);
	private bool _rollSelect;
	private readonly List<Vector2I> _rollDirs = new();
	private float _noMoneyT;
	private string _noMoneyMsg = "";
	private readonly Rect2[] _shopBtns = new Rect2[3];
	private readonly List<Floater> _floaters = new();
	private readonly List<Bomb> _bombs = new();
	private readonly List<Particle> _parts = new();
	private class Mob { public Vector2I Pos; public Vector2 Vis; public MobDef Def; public int Hp; public float HurtT; public int Skip; public int Distract; }
	private class Item { public ItemDef Def; }
	private class TileRect { public int x { get; set; } public int y { get; set; } public int w { get; set; } public int h { get; set; } }
	private class Floater { public Vector2 Cell; public string Text; public Color Col; public float T; }
	private class Bomb { public Vector2I Cell; public int Fuse; }
	private class Particle { public Vector2 Pos; public Vector2 Vel; public float T; public float MaxT; public Color Col; public float Size; }

	private bool LowHp => _hp * 10 <= _maxHp * 3;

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
		_logLabel = new Label { Position = new Vector2(12, 676), Visible = false };
		_logLabel.AddThemeFontSizeOverride("font_size", 15);
		_logLabel.AddThemeColorOverride("font_color", new Color("9aa9c9"));
		_logLabel.AddThemeFontOverride("font", _font);
		AddChild(_logLabel);
		_seedInput = new LineEdit
		{
			PlaceholderText = "Код карты (пусто = случайный)",
			Position = new Vector2((1024 - 260) / 2f, 470),
			Size = new Vector2(260, 28)
		};
		_seedInput.AddThemeFontOverride("font", _font);
		_seedInput.AddThemeFontSizeOverride("font_size", 14);
		_seedInput.TextSubmitted += OnSeedSubmitted;
		AddChild(_seedInput);
		_mobDefs = JsonSerializer.Deserialize<List<MobDef>>(FileAccess.GetFileAsString("res://data/mobs.json"));
		_itemDefs = JsonSerializer.Deserialize<List<ItemDef>>(FileAccess.GetFileAsString("res://data/items.json"));
		LoadTiles();
		SyncMenuWidgets();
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

	private void AddFloater(Vector2I cell, string text, Color col)
		=> _floaters.Add(new Floater { Cell = cell, Text = text, Col = col, T = 0.9f });

	private float BreathScale(Vector2 vis, float hurtT, bool breathes)
	{
		float s = 1f;
		if (breathes)
			s += Mathf.Sin(Time.GetTicksMsec() / 550f + vis.X * 3.1f + vis.Y * 7.7f) * 0.06f;
		s += (hurtT / 0.18f) * 0.18f;
		return s;
	}

	private void Sprite(string key, Vector2 cell, Vector2 off, Color? mod = null, float scale = 1f)
	{
		if (_sheet == null || !_tex.TryGetValue(key, out var t))
			return;
		var center = off + new Vector2((cell.X + 0.5f) * Cell, (cell.Y + 0.5f) * Cell);
		float size = Cell * scale;
		DrawTextureRect(t, new Rect2(center - new Vector2(size / 2f, size / 2f), new Vector2(size, size)), false, mod);
	}

	private bool Buy(int price, Action apply)
	{
		if (_gold < price)
			return false;
		_gold -= price;
		apply();
		Play("pickup");
		return true;
	}

	private void ShowNoMoney(string what)
	{
		_noMoneyT = 1.3f;
		_noMoneyMsg = $"Не хватает золота на {what}";
		Play("hit");
	}

	private void ShopTry(int idx)
	{
		switch (idx)
		{
			case 0:
				if (!Buy(PriceBomb, () => { _bombCount++; Log("Куплена бомба. B — поставить."); }))
					ShowNoMoney("бомбу");
				break;
			case 1:
				if (_armor >= 3) { Log("Броня уже максимальна."); break; }
				if (!Buy(PriceArmor, () => { _armor++; Log($"Куплена броня: {_armor}/3."); }))
					ShowNoMoney("броню");
				break;
			case 2:
				if (_potions >= 3) { Log("Сумка полна."); break; }
				if (!Buy(PricePotion, () => { _potions++; Log($"Куплено зелье: {_potions}/3."); }))
					ShowNoMoney("зелье");
				break;
		}
		QueueRedraw();
	}

	private void DropCoins(Vector2I pos)
	{
		int g = _rng.RandiRange(2, 5);
		_gold += g;
		AddFloater(pos, $"+{g} з", new Color("ffd75e"));
		for (int i = 0; i < 6; i++)
		{
			float ang = (float)GD.RandRange(0, Mathf.Tau);
			_parts.Add(new Particle
			{
				Pos = new Vector2(pos.X + 0.5f, pos.Y + 0.5f),
				Vel = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 1.5f,
				T = 0.4f, MaxT = 0.4f, Col = new Color("ffd75e"), Size = 4f
			});
		}
		Play("pickup");
	}

	private void SpawnSparks(Vector2I cell, int count, Color col)
	{
		for (int i = 0; i < count; i++)
		{
			float ang = (float)GD.RandRange(0, Mathf.Tau);
			_parts.Add(new Particle
			{
				Pos = new Vector2(cell.X + 0.5f, cell.Y + 0.5f),
				Vel = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 2.5f,
				T = 0.3f, MaxT = 0.3f, Col = col, Size = 3f
			});
		}
	}

	private void Explode(Vector2I c)
	{
		Play("bomb");
		_shakeT = 0.5f;
		AddFloater(c, "БУМ!", new Color("ffb347"));
		for (int i = 0; i < 26; i++)
		{
			float ang = i / 26f * Mathf.Tau;
			float sp = (float)GD.RandRange(2f, 4.5f);
			_parts.Add(new Particle
			{
				Pos = new Vector2(c.X + 0.5f, c.Y + 0.5f),
				Vel = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * sp,
				T = 0.5f, MaxT = 0.5f,
				Col = i % 2 == 0 ? new Color("ffb347") : new Color("e05a5a"),
				Size = 5f
			});
		}
		foreach (var m in _mobs.ToArray())
			if (Mathf.Max(Mathf.Abs(m.Pos.X - c.X), Mathf.Abs(m.Pos.Y - c.Y)) <= 2)
			{
				_mobs.Remove(m);
				_kills++;
				Log($"{m.Def.name} испарился.");
				DropCoins(m.Pos);
			}
		if (Mathf.Max(Mathf.Abs(_player.X - c.X), Mathf.Abs(_player.Y - c.Y)) <= 2)
		{
			int dmg = Mathf.Max(1, 6 - _armor);
			_hp -= dmg;
			_playerHurtT = 0.18f;
			AddFloater(_player, $"-{dmg}", new Color("e05a5a"));
			Log("Тебя задело взрывом!");
			if (_hp <= 0)
			{
				_state = State.Dead;
				Log("Ты подорвался на собственной бомбе...");
			}
		}
	}

	private void TickBombs()
	{
		for (int i = _bombs.Count - 1; i >= 0; i--)
		{
			_bombs[i].Fuse--;
			if (_bombs[i].Fuse <= 0)
			{
				var c = _bombs[i].Cell;
				_bombs.RemoveAt(i);
				Explode(c);
			}
			else Play("pickup");
		}
	}

	private void EndTurn()
	{
		MobsTurn();
		TickBombs();
		if (_rollCd > 0)
			_rollCd--;
		UpdateFov();
	}

	private void SyncMenuWidgets()
	{
		if (_seedInput == null)
			return;
		_seedInput.Visible = (_state == State.Menu);
		if (_state == State.Menu)
			_seedInput.ReleaseFocus();
	}

	private void OnSeedSubmitted(string s)
	{
		if (_state != State.Menu)
			return;
		if (ulong.TryParse(s, out var sd))
			NewRun(sd);
	}

	private void NewRun(ulong seed)
	{
		_seed = seed;
		_depth = 1;
		_hp = _maxHp;
		_atk = 3;
		_kills = 0;
		_potions = 0;
		_gold = 0;
		_bombCount = 0;
		_armor = 0;
		_swords = 0;
		_rollCd = 0;
		_rollSelect = false;
		_rollDirs.Clear();
		_noMoneyT = 0f;
		_lastDir = new Vector2I(0, 1);
		_warnedLow = false;
		_shopOpen = false;
		_log.Clear();
		_floaters.Clear();
		_bombs.Clear();
		_parts.Clear();
		NextFloor();
		_state = State.Play;
		SyncMenuWidgets();
		Log("Добро пожаловать в CrossRogue. дойди до лестницы > на 5 этаже.");
	}

	private void NextFloor()
	{
		_d.Generate(_seed + (ulong)_depth * 7919);
		_player = _d.Start;
		_playerVis = _player;
		_floorFade = 0f;
		_rollSelect = false;
		_rollDirs.Clear();
		_mobs.Clear();
		_items.Clear();
		_seen.Clear();
		_bombs.Clear();
		_shopOpen = false;
		if (_d.Rooms.Count >= 3)
		{
			_hasShopRoom = true;
			_shopRoom = _d.Rooms[1];
			_merchant = _shopRoom.GetCenter();
		}
		else
		{
			_hasShopRoom = false;
			_merchant = new Vector2I(-1, -1);
		}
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
			if (_hasShopRoom && _shopRoom.HasPoint(p))
				continue;
			var def = _mobDefs[_rng.RandiRange(0, _mobDefs.Count - 1)];
			_mobs.Add(new Mob { Pos = p, Vis = p, Def = def, Hp = def.hp + _depth });
		}
		for (int i = 0; i < 4; i++)
		{
			var p = floors[_rng.RandiRange(0, floors.Count - 1)];
			if (p == _player || _items.ContainsKey(p))
				continue;
			if (_hasShopRoom && _shopRoom.HasPoint(p))
				continue;
			_items[p] = new Item { Def = _itemDefs[_rng.RandiRange(0, _itemDefs.Count - 1)] };
		}
		UpdateFov();
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		float k = Mathf.Min(1f, dt * 14f);
		_playerVis += (_player - _playerVis) * k;
		foreach (var m in _mobs)
		{
			m.Vis += (m.Pos - m.Vis) * k;
			if (m.HurtT > 0)
				m.HurtT = Mathf.Max(0, m.HurtT - dt);
		}
		for (int i = _parts.Count - 1; i >= 0; i--)
		{
			_parts[i].Pos += _parts[i].Vel * dt;
			_parts[i].T -= dt;
			if (_parts[i].T <= 0)
				_parts.RemoveAt(i);
		}
		if (_shakeT > 0)
			_shakeT = Mathf.Max(0, _shakeT - dt);
		if (_playerHurtT > 0)
			_playerHurtT = Mathf.Max(0, _playerHurtT - dt);
		if (_noMoneyT > 0)
			_noMoneyT = Mathf.Max(0, _noMoneyT - dt);
		if (_floorFade < 1f)
			_floorFade = Mathf.Min(1f, _floorFade + dt * 3f);
		for (int i = _floaters.Count - 1; i >= 0; i--)
		{
			_floaters[i].T -= dt;
			if (_floaters[i].T <= 0)
				_floaters.RemoveAt(i);
		}
		QueueRedraw();
	}

	public override void _Input(InputEvent @event)
	{
		if (@event is InputEventMouse m)
		{
			_mouse = m.Position;
			if (_debugSheet || _shopOpen || _rollSelect)
				QueueRedraw();
		}
		if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left && _shopOpen)
		{
			for (int i = 0; i < 3; i++)
				if (_shopBtns[i].HasPoint(mb.Position))
				{
					ShopTry(i);
					return;
				}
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
		if (k.Keycode == Key.Tab)
		{
			_showLog = !_showLog;
			_logLabel.Visible = _showLog;
			return;
		}
		if (_rollSelect)
		{
			if (k.Keycode == Key.Escape)
			{
				_rollSelect = false;
				_rollDirs.Clear();
				QueueRedraw();
				return;
			}
			Vector2I rd = k.Keycode switch
			{
				Key.Up or Key.W => new Vector2I(0, -1),
				Key.Down or Key.S => new Vector2I(0, 1),
				Key.Left or Key.A => new Vector2I(-1, 0),
				Key.Right or Key.D => new Vector2I(1, 0),
				_ => Vector2I.Zero
			};
			if (rd == Vector2I.Zero)
				return;
			if (!_rollDirs.Contains(rd))
			{
				Log("Туда не перекатиться.");
				return;
			}
			var mid = _player + rd;
			var land = _player + rd * 2;
			var victim = MobAt(mid);
			if (victim != null)
				victim.Skip = 1;
			_player = land;
			_rollCd = 3;
			_lastDir = rd;
			_rollSelect = false;
			_rollDirs.Clear();
			Log(victim != null ? "Перекат через противника — он не успел ударить!" : "Перекат!");
			SpawnSparks(mid, 5, new Color("9aa9c9"));
			SpawnSparks(land, 5, new Color("9aa9c9"));
			Play("hit");
			EndTurn();
			return;
		}
		if (_shopOpen)
		{
			if (k.Keycode == Key.Escape || k.Keycode == Key.E)
			{
				_shopOpen = false;
				QueueRedraw();
				return;
			}
			if (k.Keycode == Key.Key1)
				ShopTry(0);
			else if (k.Keycode == Key.Key2)
				ShopTry(1);
			else if (k.Keycode == Key.Key3)
				ShopTry(2);
			QueueRedraw();
			return;
		}
		if (_state == State.Menu)
		{
			if (k.Keycode == Key.Escape && _seedInput != null && _seedInput.HasFocus())
			{
				_seedInput.ReleaseFocus();
				QueueRedraw();
				return;
			}
			SyncMenuWidgets();
			if (k.Keycode == Key.F3) { _demoSeed = !_demoSeed;
				Log(_demoSeed ? "Демо-код карты: 12345 (повторяемо)" : "Случайный код карты");
				QueueRedraw(); return; }
			if (k.Keycode == Key.Enter)
				NewRun(_demoSeed ? 12345UL : (ulong)Time.GetTicksMsec());
			QueueRedraw();
			return;
		}
		if (_state == State.Dead || _state == State.Win)
		{
			if (k.Keycode == Key.R)
				NewRun((ulong)Time.GetTicksMsec());
			if (k.Keycode == Key.Escape)
			{
				_state = State.Menu;
				SyncMenuWidgets();
			}
			QueueRedraw();
			return;
		}
		if (k.Keycode == Key.Escape)
		{
			_state = State.Menu;
			SyncMenuWidgets();
			QueueRedraw();
			return;
		}
		if (k.Keycode == Key.Space)
		{
			EndTurn();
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
				AddFloater(_player, $"+{v}", new Color("7fd67f"));
				if (!LowHp)
					_warnedLow = false;
				Play("pickup");
				EndTurn();
			}
			return;
		}
		if (k.Keycode == Key.B)
		{
			if (_bombCount <= 0)
				Log("Бомб нет. Купи у торговца.");
			else
			{
				_bombCount--;
				_bombs.Add(new Bomb { Cell = _player, Fuse = 5 });
				Log("Бомба установлена: взрыв через 5 ходов! Отойди!");
				Play("pickup");
				EndTurn();
			}
			return;
		}
		if (k.Keycode == Key.C)
		{
			if (_rollCd > 0)
				Log($"Перекат восстановится через {_rollCd} ход(а).");
			else
			{
				_rollDirs.Clear();
				var four = new[] { new Vector2I(0, -1), new Vector2I(0, 1), new Vector2I(-1, 0), new Vector2I(1, 0) };
				foreach (var rd in four)
				{
					var mid = _player + rd;
					var land = _player + rd * 2;
					if (_d.IsWall(mid.X, mid.Y) || (_hasShopRoom && mid == _merchant))
						continue;
					if (!_d.IsFloor(land.X, land.Y) || MobAt(land) != null || (_hasShopRoom && land == _merchant))
						continue;
					_rollDirs.Add(rd);
				}
				if (_rollDirs.Count == 0)
					Log("Перекатывать некуда.");
				else
				{
					_rollSelect = true;
					Play("pickup");
					Log("Выбери направление переката (WASD/стрелки, Esc — отмена).");
				}
				QueueRedraw();
			}
			return;
		}
		if (k.Keycode == Key.E)
		{
			if (_hasShopRoom && Mathf.Abs(_player.X - _merchant.X) + Mathf.Abs(_player.Y - _merchant.Y) == 1)
			{
				_shopOpen = true;
				Log("Торговец: «Смотри товар, путник».");
				QueueRedraw();
			}
			else
				Log("Рядом нет торговца.");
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
		_lastDir = dir;
		if (_hasShopRoom && target == _merchant)
		{
			_shopOpen = true;
			Log("Торговец: «Смотри товар, путник».");
			QueueRedraw();
			return;
		}
		var mob = MobAt(target);
		if (mob != null)
		{
			mob.Hp -= _atk;
			mob.HurtT = 0.18f;
			AddFloater(target, $"-{_atk}", new Color("ffd75e"));
			SpawnSparks(target, 1 + Mathf.Min(_swords, 4), new Color("ffd75e"));
			Log($"Ты бьёшь: {mob.Def.name} -{_atk} HP.");
			Play("hit");
			if (mob.Hp <= 0)
			{
				_mobs.Remove(mob);
				_kills++;
				Log($"{mob.Def.name} погиб.");
				DropCoins(target);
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
					_swords++;
					Log($"Меч: атака +{it.Def.value}. Аура силы растёт ({_swords}).");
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
		EndTurn();
	}

	private void Wander(Mob m)
	{
		var dirs = new[] { new Vector2I(1, 0), new Vector2I(-1, 0), new Vector2I(0, 1), new Vector2I(0, -1) };
		var d = dirs[_rng.RandiRange(0, 3)];
		var np = m.Pos + d;
		if (_d.IsFloor(np.X, np.Y) && np != _player && MobAt(np) == null && !(_hasShopRoom && np == _merchant))
			m.Pos = np;
	}

	private void MobsTurn()
	{
		foreach (var m in _mobs.ToArray())
		{
			int dist = Mathf.Abs(m.Pos.X - _player.X) + Mathf.Abs(m.Pos.Y - _player.Y);
			if (dist == 1)
			{
				if (m.Skip > 0)
				{
					m.Skip--;
					continue;
				}
				int dmg = Mathf.Max(1, m.Def.atk - _armor);
				_hp -= dmg;
				_shakeT = 0.3f;
				_playerHurtT = 0.18f;
				AddFloater(_player, $"-{dmg}", new Color("e05a5a"));
				Log($"{m.Def.name} бьёт тебя: -{dmg} HP" + (_armor > 0 ? " (броня держит)" : "") + ".");
				Play("hit");
				if (_hp <= 0)
				{
					_state = State.Dead;
					Play("death");
					Log("Ты погиб...");
					return;
				}
				if (LowHp && !_warnedLow)
				{
					_warnedLow = true;
					Log("Критическое состояние! Выпей зелье [H]!");
				}
				continue;
			}
			if (!_vis.Contains(m.Pos))
				continue;
			if (m.Distract > 0)
			{
				Wander(m);
				m.Distract--;
				continue;
			}
			if (_rng.Randf() < 0.25f)
			{
				m.Distract = _rng.RandiRange(1, 3);
				Wander(m);
				continue;
			}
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
		_hud.Text = $"HP {_hp}/{_maxHp}  Атк {_atk}  Зелья {_potions}/3 [H]  Бомбы {_bombCount} [B]  Броня {_armor}  Золото {_gold}  Этаж {_depth}/{MaxDepth}  Код карты {_seed}";
		_hud.AddThemeColorOverride("font_color", LowHp ? new Color("e05a5a") : Colors.White);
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

	private void DrawArrow(Vector2 center, Vector2I dir, Color col)
	{
		Vector2[] pts;
		if (dir == new Vector2I(0, -1))
			pts = new[] { new Vector2(center.X - 7f, center.Y + 5f), new Vector2(center.X + 7f, center.Y + 5f), new Vector2(center.X, center.Y - 7f) };
		else if (dir == new Vector2I(0, 1))
			pts = new[] { new Vector2(center.X - 7f, center.Y - 5f), new Vector2(center.X + 7f, center.Y - 5f), new Vector2(center.X, center.Y + 7f) };
		else if (dir == new Vector2I(-1, 0))
			pts = new[] { new Vector2(center.X + 5f, center.Y - 7f), new Vector2(center.X + 5f, center.Y + 7f), new Vector2(center.X - 7f, center.Y) };
		else
			pts = new[] { new Vector2(center.X - 5f, center.Y - 7f), new Vector2(center.X - 5f, center.Y + 7f), new Vector2(center.X + 7f, center.Y) };
		DrawColoredPolygon(pts, col);
	}

	private void DrawTextCentered(Vector2 pos, string t, int size, Color c)
	{
		var sz = _font.GetStringSize(t, HorizontalAlignment.Left, -1, size);
		DrawString(_font, pos - sz / 2f, t, HorizontalAlignment.Left, -1, size, c);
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
			int ts = 44 + (int)(Mathf.Sin(Time.GetTicksMsec() / 400f) * 2f);
			Centered("CROSSROGUE", 300, ts, new Color("e8c15a"));
			Centered("кроссплатформенный roguelike", 350, 20, Colors.White);
			Centered("Enter — начать игру", 400, 20, new Color("9aa9c9"));
			Centered("WASD — ход/атака, C — перекат, H — зелье, B — бомба, E — лавка, Tab — лог, F3 - демо-код, клик в поле + Enter - свой код", 430, 16, new Color("9aa9c9"));
			Centered("цифра над врагом — ударов до победы · значок у героя — готовность переката", 455, 14, new Color("7f8aa3"));
			return;
		}
		var shake = _shakeT > 0
			? new Vector2((float)GD.RandRange(-1, 1), (float)GD.RandRange(-1, 1)) * (_shakeT * 14f)
			: Vector2.Zero;
		var off = new Vector2((vp.X - _d.W * Cell) / 2f, 40) + shake;
		for (int y = 0; y < _d.H; y++)
			for (int x = 0; x < _d.W; x++)
			{
				var p = new Vector2I(x, y);
				if (!_seen.Contains(p))
					continue;
				bool vis = _vis.Contains(p);
				var c = _d.IsWall(x, y) ? new Color("3a4152") : new Color("171a22");
				if (_hasShopRoom && _shopRoom.HasPoint(p))
					c = new Color("4b3a5e");
				if (!vis)
					c = c.Darkened(0.55f);
				DrawRect(new Rect2(off + new Vector2(x * Cell, y * Cell), new Vector2(Cell - 1, Cell - 1)), c);
				if (vis)
					Sprite(_d.IsWall(x, y) ? "wall" : "floor", p, off);
			}
		foreach (var kv in _items)
			if (_vis.Contains(kv.Key))
			{
				float bob = Mathf.Sin(Time.GetTicksMsec() / 250f + kv.Key.X * 7 + kv.Key.Y * 13) * 2f;
				var bo = off + new Vector2(0, bob);
				var ik = kv.Value.Def.effect == "heal" ? "potion" : "sword";
				if (_tex.ContainsKey(ik))
					Sprite(ik, kv.Key, bo);
				else
					Glyph(kv.Key, kv.Value.Def.glyph, kv.Value.Def.color, bo);
			}
		if (_seen.Contains(_d.Stairs))
		{
			float pulse = 0.75f + 0.25f * Mathf.Sin(Time.GetTicksMsec() / 300f);
			if (_tex.ContainsKey("stairs"))
				Sprite("stairs", _d.Stairs, off, new Color(1, 1, 1, pulse));
			else
				Glyph(_d.Stairs, ">", _vis.Contains(_d.Stairs) ? "7fd67f" : "3f6b3f", off);
		}
		foreach (var m in _mobs)
			if (_vis.Contains(m.Pos))
			{
				var mk = MobKey(m.Def.name);
				float sc = BreathScale(m.Vis, m.HurtT, mk != "skeleton");
				if (_tex.ContainsKey(mk))
					Sprite(mk, m.Vis, off, null, sc);
				else
					Glyph(m.Vis, m.Def.glyph, m.Def.color, off, sc);
				if (m.HurtT > 0)
					DrawRect(new Rect2(off + new Vector2(m.Vis.X * Cell, m.Vis.Y * Cell), new Vector2(Cell, Cell)),
						new Color(1, 1, 1, (m.HurtT / 0.18f) * 0.65f));
				if (m.Distract > 0)
					DrawString(_font, off + new Vector2(m.Vis.X * Cell + 10f, m.Vis.Y * Cell + 2f), "?", HorizontalAlignment.Left, -1, 16,
						new Color("9aa9c9", 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 200f)));
				int myHits = Mathf.CeilToInt((float)m.Hp / Mathf.Max(1, _atk));
				int mobDmg = Mathf.Max(1, m.Def.atk - _armor);
				int mobHits = Mathf.CeilToInt((float)_hp / mobDmg);
				Color tc = myHits < mobHits ? new Color("7fd67f") : (myHits == mobHits ? new Color("e8c15a") : new Color("e05a5a"));
				var tpos = new Vector2(off.X + (m.Vis.X + 0.5f) * Cell, off.Y + m.Vis.Y * Cell - 6f);
				DrawTextCentered(tpos, myHits.ToString(), 12, tc);
				DrawRect(new Rect2(tpos - new Vector2(8f, 7f), new Vector2(16f, 2f)), new Color(tc.R, tc.G, tc.B, 0.55f));
			}
		if (_hasShopRoom && _seen.Contains(_merchant))
		{
			var mc = off + new Vector2((_merchant.X + 0.5f) * Cell, (_merchant.Y + 0.5f) * Cell);
			float mg = 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 400f);
			DrawCircle(mc, Cell * 0.6f, new Color(0.95f, 0.8f, 0.3f, 0.10f + 0.08f * mg));
			bool nearShop = Mathf.Abs(_player.X - _merchant.X) + Mathf.Abs(_player.Y - _merchant.Y) == 1;
			if (nearShop)
				DrawRect(new Rect2(off + new Vector2(_merchant.X * Cell, _merchant.Y * Cell), new Vector2(Cell, Cell)),
					new Color(1f, 0.85f, 0.3f, 0.35f + 0.35f * mg));
			if (_tex.ContainsKey("merchant"))
				Sprite("merchant", _merchant, off);
			else
				Glyph(_merchant, "M", "e8c15a", off);
			float mbob = Mathf.Sin(Time.GetTicksMsec() / 250f) * 2f;
			if (nearShop)
				DrawString(_font, mc + new Vector2(-10f, -Cell * 0.7f + mbob), "[E]", HorizontalAlignment.Left, -1, 14, new Color("ffd75e", 0.6f + 0.4f * mg));
			else
				DrawString(_font, mc + new Vector2(-4f, -Cell * 0.7f + mbob), "$", HorizontalAlignment.Left, -1, 16, new Color("ffd75e", 0.5f + 0.5f * mg));
		}
		if (_rollSelect)
		{
			float rg = 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 180f);
			foreach (var rd in _rollDirs)
			{
				var land = _player + rd * 2;
				var lr = off + new Vector2(land.X * Cell, land.Y * Cell);
				DrawRect(new Rect2(lr, new Vector2(Cell, Cell)), new Color(1f, 0.85f, 0.3f, 0.25f + 0.35f * rg));
				DrawArrow(lr + new Vector2(Cell * 0.5f, Cell * 0.5f), rd, new Color("ffd75e", 0.7f + 0.3f * rg));
			}
		}
		foreach (var b in _bombs)
			if (_vis.Contains(b.Cell))
				Glyph(b.Cell, "o", Time.GetTicksMsec() / 200 % 2 == 0 ? "e05a5a" : "ffd75e", off);
		var pc = off + new Vector2((_playerVis.X + 0.5f) * Cell, (_playerVis.Y + 0.5f) * Cell);
		float glow = 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 350f);
		float aura = Mathf.Min(_swords, 4);
		DrawCircle(pc, Cell * (0.55f + 0.06f * aura), new Color(0.95f, 0.8f, 0.3f, 0.14f + 0.05f * aura + 0.10f * glow));
		float psc = BreathScale(_playerVis, _playerHurtT, true);
		if (_tex.ContainsKey("player"))
			Sprite("player", _playerVis, off, null, psc);
		else
			Glyph(_playerVis, "@", "ffd75e", off, psc);
		for (int i = 0; i < _armor; i++)
		{
			float a0 = i * 2.09f - 0.5f;
			DrawArc(pc, Cell * 0.72f, a0, a0 + 1.2f, 12, new Color("7fb0d6", 0.8f), 2f);
		}
		float abob = Mathf.Sin(Time.GetTicksMsec() / 250f) * 3f;
		float ax = off.X + (_playerVis.X + 0.5f) * Cell;
		float ay = off.Y + _playerVis.Y * Cell - 4f + abob;
		DrawColoredPolygon(new Vector2[]
		{
			new Vector2(ax - 6f, ay - 8f),
			new Vector2(ax + 6f, ay - 8f),
			new Vector2(ax, ay)
		}, new Color("ffd75e"));
		if (!_rollSelect)
		{
			var bp = off + new Vector2((_playerVis.X + 0.95f) * Cell, (_playerVis.Y + 0.15f) * Cell);
			if (_rollCd == 0)
			{
				float cg = 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 200f);
				DrawTextCentered(bp + new Vector2(1f, 1f), "C", 12, new Color(0, 0, 0, 0.6f));
				DrawTextCentered(bp, "C", 12, new Color("ffd75e", 0.6f + 0.4f * cg));
			}
			else
			{
				DrawTextCentered(bp + new Vector2(1f, 1f), _rollCd.ToString(), 12, new Color(0, 0, 0, 0.6f));
				DrawTextCentered(bp, _rollCd.ToString(), 12, new Color("9aa9c9"));
			}
		}
		foreach (var f in _floaters)
		{
			float a = Mathf.Clamp(f.T / 0.9f, 0, 1);
			var pos = off + new Vector2((f.Cell.X + 0.5f) * Cell, f.Cell.Y * Cell - (0.9f - f.T) * 28f);
			DrawString(_font, pos, f.Text, HorizontalAlignment.Center, -1, 16, new Color(f.Col.R, f.Col.G, f.Col.B, a));
		}
		foreach (var p in _parts)
		{
			float a = Mathf.Clamp(p.T / p.MaxT, 0, 1);
			DrawCircle(off + p.Pos * Cell, p.Size * a, new Color(p.Col.R, p.Col.G, p.Col.B, a));
		}
		if (LowHp)
		{
			float hpPulse = 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 300f);
			DrawRect(new Rect2(Vector2.Zero, vp), new Color(0.7f, 0.04f, 0.04f, 0.08f + 0.07f * hpPulse));
			if (Time.GetTicksMsec() / 450 % 2 == 0)
				Centered("МАЛО ЗДОРОВЬЯ! H — выпить зелье", 84, 18, new Color("e05a5a"));
		}
		if (_floorFade < 1f)
			DrawRect(new Rect2(Vector2.Zero, vp), new Color(0, 0, 0, 1f - _floorFade));
		if (_shopOpen)
		{
			DrawRect(new Rect2(Vector2.Zero, vp), new Color(0, 0, 0, 0.6f));
			Centered($"ТОРГОВЕЦ   золото: {_gold}", 240, 26, new Color("e8c15a"));
			float bw = 460f, bh = 46f, bx = (vp.X - bw) / 2f, by = 290f;
			string[] labels =
			{
				$"1)  Бомба — {PriceBomb} з   (B — поставить)",
				$"2)  Броня — {PriceArmor} з   (урон -1, макс 3)",
				$"3)  Зелье — {PricePotion} з   (H — выпить, макс 3)"
			};
			int[] prices = { PriceBomb, PriceArmor, PricePotion };
			for (int i = 0; i < 3; i++)
			{
				var r = new Rect2(bx, by + i * 56f, bw, bh);
				_shopBtns[i] = r;
				bool afford = _gold >= prices[i];
				bool hover = r.HasPoint(_mouse);
				DrawRect(r, new Color(hover ? "2a2f3e" : "1a1e29"));
				DrawRect(new Rect2(r.Position, new Vector2(r.Size.X, 2f)), new Color(afford ? "e8c15a" : "5a5a5a"));
				DrawString(_font, r.Position + new Vector2(16f, 30f), labels[i], HorizontalAlignment.Left, -1, 17,
					afford ? (hover ? Colors.White : new Color("d8d8d8")) : new Color("8a6a6a"));
			}
			Centered("Клик по кнопке или клавиши 1/2/3.  Esc или E — выйти", 470, 15, new Color("9aa9c9"));
		}
		if (_noMoneyT > 0)
		{
			float na = Mathf.Clamp(_noMoneyT / 1.3f, 0, 1);
			float blink = Time.GetTicksMsec() / 120 % 2 == 0 ? 1f : 0.6f;
			var nr = new Rect2((vp.X - 360f) / 2f, vp.Y - 150f, 360f, 70f);
			DrawRect(nr, new Color(0.12f, 0.02f, 0.02f, 0.85f * na));
			DrawRect(new Rect2(nr.Position, new Vector2(nr.Size.X, 3f)), new Color("e05a5a", na * blink));
			DrawString(_font, nr.Position + new Vector2(20f, 30f), "НЕТ ДЕНЕГ", HorizontalAlignment.Left, -1, 24, new Color("e05a5a", na * blink));
			DrawString(_font, nr.Position + new Vector2(20f, 54f), _noMoneyMsg, HorizontalAlignment.Left, -1, 14, new Color("ffb0b0", na));
		}
		if (_state == State.Dead || _state == State.Win)
		{
			DrawRect(new Rect2(0, 250, vp.X, 180), new Color(0, 0, 0, 0.78f));
			Centered(_state == State.Dead ? "ТЫ ПОГИБ" : "ПОБЕДА: 5 ЭТАЖЕЙ ПРОЙДЕНЫ", 300, 36, _state == State.Dead ? new Color("e05a5a") : new Color("7fd67f"));
			Centered($"Этаж {_depth}, убито врагов: {_kills}, золото {_gold}, Код карты {_seed}", 350, 20, Colors.White);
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

	private void Glyph(Vector2 c, string g, string col, Vector2 off, float scale = 1f)
	{
		float size = 22f * scale;
		DrawChar(_font, off + new Vector2(c.X * Cell + 15f - 6.5f * scale, c.Y * Cell + 22f * scale), g, (int)size, new Color(col));
	}

	private void Centered(string t, float y, int size, Color c)
	{
		float w = _font.GetStringSize(t, HorizontalAlignment.Left, -1, size).X;
		DrawString(_font, new Vector2((GetViewportRect().Size.X - w) / 2, y), t, HorizontalAlignment.Left, -1, size, c);
	}
}
