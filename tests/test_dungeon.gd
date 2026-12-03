extends GutTest
const Dungeon = preload("res://src/core/Dungeon.cs")

func _hash(d):
	var s = ""
	for y in d.H:
		for x in d.W:
			s += "1" if d.IsWall(x, y) else "0"
	return s.hash()

func _all_floors(d):
	var res = []
	for y in d.H:
		for x in d.W:
			if d.IsFloor(x, y):
				res.append(Vector2i(x, y))
	return res

# --- детерминизм ---
func test_same_seed_same_map():
	var a = Dungeon.new(); var b = Dungeon.new()
	a.Generate(123); b.Generate(123)
	assert_eq(_hash(a), _hash(b), "генерация не детерминирована по сиду")

func test_different_seeds_give_different_maps():
	var a = Dungeon.new(); var b = Dungeon.new()
	a.Generate(1); b.Generate(2)
	assert_ne(_hash(a), _hash(b), "разные седы дали одинаковую карту")

# --- связность (главное свойство рогалика) ---
func test_all_floor_reachable():
	var d = Dungeon.new(); d.Generate(42)
	var reach = d.FloodFill(d.Start)
	for p in _all_floors(d):
		assert_true(reach.has(p), "недостижимая клетка карты: %s" % [p])

func test_stairs_reachable():
	var d = Dungeon.new(); d.Generate(7)
	assert_true(d.FloodFill(d.Start).has(d.Stairs), "лестница недостижима")

func test_start_is_floor():
	var d = Dungeon.new(); d.Generate(99)
	assert_true(d.IsFloor(d.Start.x, d.Start.y), "старт внутри стены")

func test_rooms_do_not_overlap():
	var d = Dungeon.new(); d.Generate(11)
	for i in d.Rooms.size():
		for j in range(i + 1, d.Rooms.size()):
			assert_false(d.Rooms[i].intersects(d.Rooms[j].grow(1)), "комнаты пересекаются")

# --- поле зрения ---
func test_fov_contains_origin():
	var d = Dungeon.new(); d.Generate(5)
	assert_true(d.Fov(d.Start, 8).has(d.Start), "игрок не видит собственную клетку")

func test_fov_short_radius_excludes_far_cell():
	var d = Dungeon.new(); d.Generate(13)
	var far = null
	for p in _all_floors(d):
		if absi(p.x - d.Start.x) + absi(p.y - d.Start.y) > 1:
			far = p; break
	assert_not_null(far, "на карте нет дальней клетки")
	assert_false(d.Fov(d.Start, 1).has(far), "FOV радиуса 1 видит слишком далеко")

# --- границы карты ---
func test_out_of_bounds_is_wall():
	var d = Dungeon.new(); d.Generate(3)
	assert_true(d.IsWall(-1, 0), "левая граница не стена")
	assert_true(d.IsWall(d.W, 0), "правая граница не стена")
	assert_true(d.IsWall(0, -1), "верхняя граница не стена")
	assert_true(d.IsWall(0, d.H), "нижняя граница не стена")
	assert_false(d.IsFloor(-1, 0), "за пределами карты есть пол")

# --- стабильность на наборе сидов ---
func test_generation_stable_across_seeds():
	for seed in [1, 7, 42, 99, 1234]:
		var d = Dungeon.new(); d.Generate(seed)
		assert_true(d.IsFloor(d.Start.x, d.Start.y), "старт в стене на сиде %d" % seed)
		var reach = d.FloodFill(d.Start)
		for p in _all_floors(d):
			assert_true(reach.has(p), "разрыв связности на сиде %d, клетка %s" % [seed, p])
