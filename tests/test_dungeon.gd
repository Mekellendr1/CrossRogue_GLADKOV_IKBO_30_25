extends GutTest
const Dungeon = preload("res://src/core/Dungeon.cs")

func _hash(d):
	var s = ""
	for y in d.H:
		for x in d.W:
			s += "1" if d.IsWall(x, y) else "0"
	return s.hash()

func test_same_seed_same_map():
	var a = Dungeon.new(); var b = Dungeon.new()
	a.Generate(123); b.Generate(123)
	assert_eq(_hash(a), _hash(b), "генерация не детерминирована")

func test_all_floor_reachable():
	var d = Dungeon.new(); d.Generate(42)
	var reach = d.FloodFill(d.Start)
	for y in d.H:
		for x in d.W:
			if d.IsFloor(x, y):
				assert_true(reach.has(Vector2i(x, y)), "недостижимая клетка карты")

func test_stairs_reachable():
	var d = Dungeon.new(); d.Generate(7)
	assert_true(d.FloodFill(d.Start).has(d.Stairs))

func test_start_is_floor():
	var d = Dungeon.new(); d.Generate(99)
	assert_true(d.IsFloor(d.Start.x, d.Start.y))

func test_fov_contains_origin():
	var d = Dungeon.new(); d.Generate(5)
	assert_true(d.Fov(d.Start, 8).has(d.Start))
