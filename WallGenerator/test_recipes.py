import json
import unittest
from pathlib import Path

from wallgen import unique, validate
from layout import expand, SCENE


class WallRecipes(unittest.TestCase):
    def test_published_examples(self):
        for path in (Path(__file__).parent / "examples").glob("*.json"):
            with self.subTest(path=path.name):
                self.assertEqual(validate(json.loads(path.read_text()))["id"], path.stem)

    def test_protected_material_and_unsupported_combinations(self):
        base = {"schema": "material-lab.wall/v1", "id": "sample", "core": "s-brick"}
        invalid = [
            {"sizeM": [8, 2, .3]},
            {"strength": .5},
            {"opening": {"widthM": 1.2, "sillCourses": 0, "centerM": 1.0}},
            {"opening": {"widthM": 1.2, "sillCourses": 1.5}},
            {"opening": {"widthM": 1.2, "sillCourses": 0}, "plasterM": .05},
            {"backing": {"gapM": float("nan")}},
            {"core": "concrete", "sizeM": [3, 2, False]},
        ]
        for patch in invalid:
            with self.subTest(patch=patch), self.assertRaisesRegex(ValueError, "wall"):
                validate({**base, **patch})

    def test_independent_parts_and_alignment(self):
        directory = Path(__file__).parent / "examples"
        parts = expand(json.loads((directory / "corner.json").read_text()))
        thin, thick = parts[-2:]
        self.assertAlmostEqual(thin["at"][0] - thin["sizeM"][2]/2,
                               thick["at"][0] - thick["sizeM"][2]/2)
        fence = {"id": "f", "core": "fence", "rails": [.45, 1.60]}
        recipe = {"id": "pair", "schema": SCENE, "parts": [fence]}
        self.assertIn(1.60, expand(recipe)[0]["rows"])
        for changes in ({"at": [0, 1, 0]}, {"rails": [1.6, .45]}, {"weldTo": "other"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                expand(dict(recipe, parts=[dict(fence, **changes)]))
        with self.assertRaises(ValueError):
            expand(dict(recipe, parts=[fence, fence]))

    def test_duplicate_keys(self):
        with self.assertRaisesRegex(ValueError, "Duplicate JSON key"):
            json.loads('{"core":"concrete","core":"s-brick"}', object_pairs_hook=unique)


if __name__ == "__main__":
    unittest.main()
