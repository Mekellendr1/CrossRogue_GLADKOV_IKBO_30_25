extends GutTest

func _load_json(path):
	var text = FileAccess.get_file_as_string(path)
	assert_not_null(text, "не читается файл %s" % path)
	var data = JSON.parse_string(text)
	assert_not_null(data, "невалидный JSON в %s" % path)
	return data

func test_mobs_schema():
	var mobs = _load_json("res://data/mobs.json")
	assert_gt(mobs.size(), 0, "список мобов пуст")
	for m in mobs:
		for key in ["name", "glyph", "color", "hp", "atk"]:
			assert_true(m.has(key), "у моба нет поля %s" % key)
		assert_gt(int(m["hp"]), 0, "hp моба должен быть > 0")
		assert_gt(int(m["atk"]), 0, "atk моба должен быть > 0")
		assert_eq(String(m["glyph"]).length(), 1, "glyph должен быть один символ")

func test_items_schema():
	var items = _load_json("res://data/items.json")
	assert_gt(items.size(), 0, "список предметов пуст")
	var allowed = ["heal", "atk"]
	for it in items:
		for key in ["name", "glyph", "color", "effect", "value"]:
			assert_true(it.has(key), "у предмета нет поля %s" % key)
		assert_has(allowed, String(it["effect"]), "неизвестный эффект предмета")
		assert_gt(int(it["value"]), 0, "value предмета должен быть > 0")
		assert_eq(String(it["glyph"]).length(), 1, "glyph должен быть один символ")
