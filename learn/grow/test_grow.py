"""Offline unit tests for learn/grow.

Run from the worktree root:
    python3 -m unittest discover -s learn/grow -v
or directly:
    python3 learn/grow/test_grow.py -v
"""
import copy
import os
import sys
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import program  # noqa: E402
import mutate  # noqa: E402


FORMAT = program.FORMAT


def prim(move="none", jump="none", use=None):
    return {"op": "prim", "move": move, "jump": jump, "use": use or {"kind": "none"}}


def seq(*items):
    return {"op": "seq", "items": list(items)}


def prog(body, params=None, name="t"):
    return {"format": FORMAT, "name": name, "params": params or [], "body": body}


def ground_guard():
    return {"pred": "grounded"}


# --------------------------------------------------------------------------- format validation

class FormatTests(unittest.TestCase):
    def test_minimal_program_is_valid(self):
        p = prog(seq(prim("left"), prim()))
        self.assertIs(program.validate(p), p)

    def test_the_five_base_actions_are_expressible(self):
        # move, jump and the three uses (dig / place / strike), plus the base sentinel.
        p = prog(seq(
            prim("right", "hold"),
            prim("none", "tap", {"kind": "dig", "target": {"dir": 3}}),
            prim("left", "none", {"kind": "place", "mode": "bridge", "dir": "right"}),
            prim("none", "none", {"kind": "strike", "hand": "shot",
                                  "entity": {"nearest_hostile": True}}),
            {"op": "base"},
        ))
        program.validate(p)

    def test_rejects_bad_programs(self):
        bad = {
            "not an object": [],
            "bad format": {"format": "nope", "body": seq()},
            "no body": {"format": FORMAT, "params": []},
            "unknown op": prog(seq({"op": "bogus"})),
            "bad move": prog(prim(move="up")),
            "bad jump": prog(prim(jump="fly")),
            "dig dir out of range": prog(
                prim(use={"kind": "dig", "target": {"dir": 9}})),
            "dig two target forms": prog(
                prim(use={"kind": "dig", "target": {"dir": 0, "cell": {"dx": 1, "dy": 0}}})),
            "dig no target": prog(prim(use={"kind": "dig"})),
            "bad place mode": prog(prim(use={"kind": "place", "mode": "stair"})),
            "bad strike hand": prog(prim(use={"kind": "strike", "hand": "sword"})),
            "if without cond": prog({"op": "if", "then": prim()}),
            "if without then": prog({"op": "if", "cond": ground_guard()}),
            "loop without max_iters": prog(
                {"op": "loop_until", "cond": ground_guard(), "body": prim()}),
            "loop zero bound": prog(
                {"op": "loop_until", "cond": ground_guard(), "body": prim(), "max_iters": 0}),
            "bad param type": prog(prim(), params=[{"name": "p", "type": "wat"}]),
            "duplicate param": prog(prim(), params=[
                {"name": "p", "type": "int", "min": 0, "max": 1},
                {"name": "p", "type": "int", "min": 0, "max": 1}]),
            "undeclared hole": prog(
                prim(use={"kind": "dig", "target": {"dir": {"$param": "nope"}}})),
            "wrong hole type": prog(
                prim(use={"kind": "dig", "target": {"dir": {"$param": "c"}}}),
                params=[{"name": "c", "type": "cell_offset"}]),
            "unknown predicate": prog(
                {"op": "if", "cond": {"pred": "enemy"}, "then": prim()}),
            "bad cmp": prog({"op": "if",
                                "cond": {"pred": "life", "cmp": "approx", "value": 3},
                                "then": prim()}),
            "bad tag field": prog({"op": "if",
                                      "cond": {"pred": "tag", "field": "kind", "cmp": "gt",
                                               "value": 1},
                                      "then": prim()}),
            "bad item property": prog({"op": "if",
                                          "cond": {"pred": "has_item", "property": "fly"},
                                          "then": prim()}),
            "empty and": prog({"op": "if", "cond": {"and": []}, "then": prim()}),
        }
        for label, p in bad.items():
            with self.subTest(label):
                with self.assertRaises(program.ProgramError):
                    program.validate(p)


# --------------------------------------------------------------------------- encoder

class EncoderTests(unittest.TestCase):
    def test_flat_length_is_chunk_count(self):
        p = prog(seq(*[prim() for _ in range(7)]))
        self.assertEqual(len(program.encode(p)), 7)

    def test_hand_written_three_chunks(self):
        # move/vert/use codes verified in GoalEnv.cs; pack = move + 3*vert + 12*use.
        p = prog(seq(
            prim("right", "hold", {"kind": "none"}),                 # 2 + 3*2 + 12*0 = 8
            prim("left", "tap", {"kind": "dig", "target": {"dir": 0}}),  # 0 + 3*1 + 12*1 = 15
            prim("none", "none", {"kind": "dig", "target": {"tag_tile": True}}),  # 1 + 0 + 12*9 = 109
        ))
        self.assertEqual(program.encode(p), [8, 15, 109])
        self.assertEqual(program.encode_triples(p), [(2, 2, 0), (0, 1, 1), (1, 0, 9)])

    def test_pack_round_trips_the_whole_space(self):
        for move in range(3):
            for vert in range(4):
                for use in range(program.N_USE):
                    code = program.pack_chunk(move, vert, use)
                    self.assertEqual(program.decode_chunk(code), (move, vert, use))

    def test_base_sentinel(self):
        p = prog(seq(prim("right"), {"op": "base"}))
        self.assertEqual(program.encode(p), [2, -1])  # right/none/none = 2, then sentinel
        self.assertEqual(program.decode_chunk(-1), (-1, -1, -1))

    def test_conditional_needs_and_uses_context(self):
        p = prog({"op": "if", "cond": ground_guard(),
                     "then": prim("right", "hold"), "else": prim("left", "tap")})
        with self.assertRaises(program.EncodingError):
            program.encode(p)  # no context
        self.assertEqual(program.encode(p, ctx={"grounded": True}), [8])
        self.assertEqual(program.encode(p, ctx={"grounded": False}), [3])  # left/tap/none

    def test_if_without_else_emits_nothing(self):
        p = prog({"op": "if", "cond": ground_guard(), "then": prim()})
        self.assertEqual(program.encode(p, ctx={"grounded": False}), [])
        self.assertEqual(program.encode(p, ctx={"grounded": True}), [1])

    def test_loop_until_is_bounded_and_condition_checked_first(self):
        p = prog({"op": "loop_until",
                     "cond": {"pred": "time_left", "cmp": "gt", "seconds": 0},
                     "body": prim("right"), "max_iters": 3})
        # condition already true: no iteration
        self.assertEqual(program.encode(p, ctx={"time_left": 5}), [])
        # never true: the bound caps the unroll
        self.assertEqual(program.encode(p, ctx={"time_left": -1}), [2, 2, 2])
        # a hole supplies the bound
        ph = prog({"op": "loop_until", "cond": {"pred": "time_left", "cmp": "gt", "seconds": 0},
                      "body": prim("right"), "max_iters": {"$param": "n"}},
                     params=[{"name": "n", "type": "int", "min": 0, "max": 5}])
        self.assertEqual(program.encode(ph, ctx={"time_left": -1}, bindings={"n": 2}), [2, 2])

    def test_max_chunks_truncates(self):
        p = prog(seq(*[prim() for _ in range(5)]))
        self.assertEqual(len(program.encode(p, max_chunks=2)), 2)

    def test_holes_must_be_bound(self):
        p = prog(prim(use={"kind": "dig", "target": {"dir": {"$param": "d"}}}),
                    params=[{"name": "d", "type": "int", "min": 0, "max": 7}])
        with self.assertRaises(program.EncodingError):
            program.encode(p)
        # dir 3 -> use 4 -> move none(1) + 12*4 = 49
        self.assertEqual(program.encode(p, bindings={"d": 3}), [49])

    def test_cell_targets_map_to_the_eight_moves(self):
        p = prog(prim(use={"kind": "dig", "target": {"cell": {"dx": 1, "dy": 0}}}))
        self.assertEqual(program.encode(p), [13])  # move none(1) + use 1 * 12
        bad = prog(prim(use={"kind": "dig", "target": {"cell": {"dx": 9, "dy": 9}}}))
        with self.assertRaises(program.EncodingError):
            program.encode(bad)

    def test_encode_validates(self):
        with self.assertRaises(program.ProgramError):
            program.encode(prog(prim(move="up")))


# --------------------------------------------------------------------------- condition evaluation

class ConditionTests(unittest.TestCase):
    def setUp(self):
        self.ctx = {
            "grounded": True,
            "velocity": {"x": 2.0, "y": -1.0},
            "life": 30, "life_max": 100,
            "tag": {"dx": 4.0, "dy": -2.0, "price": 12.0, "ctg": 3.0},
            "has": {"dig": True, "place": False, "damage": False, "heal": False},
            "time_left": 42.5,
        }

    def ev(self, cond, ctx=None):
        return program.eval_condition(cond, ctx or self.ctx)

    def test_predicates(self):
        self.assertTrue(self.ev({"pred": "grounded"}))
        self.assertTrue(self.ev({"pred": "vel_sign", "axis": "y", "sign": "neg"}))
        self.assertTrue(self.ev({"pred": "vel", "axis": "x", "cmp": "gt", "value": 1}))
        self.assertTrue(self.ev({"pred": "life", "cmp": "below", "value": 50}))
        self.assertTrue(self.ev({"pred": "life", "cmp": "below", "value": 0.5, "of_max": True}))
        self.assertTrue(self.ev({"pred": "tag", "field": "dx", "cmp": "ge", "value": 4}))
        self.assertTrue(self.ev({"pred": "tag", "field": "dy", "cmp": "lt", "value": 0}))
        self.assertTrue(self.ev({"pred": "tag", "field": "price", "cmp": "gt", "value": 10}))
        self.assertTrue(self.ev({"pred": "tag", "field": "ctg", "cmp": "le", "value": 3}))
        self.assertFalse(self.ev({"pred": "has_item", "property": "damage"}))
        self.assertTrue(self.ev({"pred": "time_left", "cmp": "gt", "seconds": 40}))
        self.assertTrue(self.ev({"and": [{"pred": "grounded"},
                                          {"pred": "time_left", "cmp": "gt", "seconds": 40}]}))
        self.assertTrue(self.ev({"or": [{"pred": "has_item", "property": "damage"},
                                         {"pred": "grounded"}]}))
        self.assertTrue(self.ev({"not": {"pred": "has_item", "property": "damage"}}))

    def test_has_item_from_an_inventory_list(self):
        ctx = {"inventory": [{"hand": "pick", "props": ["dig"]}]}
        self.assertTrue(program.eval_condition(
            {"pred": "has_item", "property": "dig", "hand": "pick"}, ctx))
        self.assertFalse(program.eval_condition(
            {"pred": "has_item", "property": "dig", "hand": "melee"}, ctx))

    def test_missing_tag_is_false(self):
        ctx = dict(self.ctx, tag=None)
        self.assertFalse(program.eval_condition(
            {"pred": "tag", "field": "price", "cmp": "gt", "value": 0}, ctx))


# --------------------------------------------------------------------------- mutators

class SpliceTests(unittest.TestCase):
    def test_inserts_and_leaves_input_alone(self):
        base = prog(seq(prim("left"), prim("right")))
        before = copy.deepcopy(base)
        frag = [prim("none", "tap")]
        out = mutate.splice(base, frag, ([], 1))
        self.assertEqual([b["move"] for b in out["body"]["items"]], ["left", "none", "right"])
        self.assertEqual(base, before)  # pure
        self.assertEqual(mutate.splice(base, frag, ([], 1)), out)  # deterministic

    def test_inserts_into_a_then_branch(self):
        base = prog({"op": "if", "cond": ground_guard(),
                        "then": seq(prim("left"), prim("right")), "else": seq(prim("none"))})
        out = mutate.splice(base, [prim("none", "hold")], (["then"], 0))
        self.assertEqual(out["body"]["then"]["items"][0]["jump"], "hold")
        # the else branch is untouched
        self.assertEqual(out["body"]["else"], base["body"]["else"])

    def test_rejects_bad_position_and_fragment(self):
        base = prog(seq(prim()))
        with self.assertRaises(program.ProgramError):
            mutate.splice(base, [prim()], ([], 9))          # past the end
        with self.assertRaises(program.ProgramError):
            mutate.splice(base, [{"op": "if", "cond": ground_guard(), "then": prim()}],
                          ([], 0))                          # control flow in a fragment


class SpecializeTests(unittest.TestCase):
    def test_wraps_whole_body(self):
        base = prog(seq(prim("left"), prim("right")))
        before = copy.deepcopy(base)
        out = mutate.specialize(base, ground_guard(), [])
        self.assertEqual(out["body"]["op"], "if")
        self.assertEqual(out["body"]["cond"], ground_guard())
        self.assertEqual(out["body"]["then"], base["body"])
        self.assertEqual(base, before)
        self.assertEqual(mutate.specialize(base, ground_guard(), []), out)

    def test_wraps_only_the_named_block(self):
        p0, p1 = prim("left"), prim("right", "hold")
        base = prog(seq(p0, p1))
        out = mutate.specialize(base, ground_guard(), [1])
        self.assertEqual(out["body"]["items"][0], p0)          # untouched
        wrapped = out["body"]["items"][1]
        self.assertEqual(wrapped["op"], "if")
        self.assertEqual(wrapped["then"], p1)
        self.assertEqual(wrapped["cond"], ground_guard())

    def test_guard_must_be_a_valid_condition(self):
        base = prog(seq(prim()))
        with self.assertRaises(program.ProgramError):
            mutate.specialize(base, {"pred": "enemy"}, [])


class ComposeTests(unittest.TestCase):
    def a(self):
        return prog(seq(prim("left")),
                       params=[{"name": "x", "type": "int", "min": 0, "max": 2}], name="a")

    def b(self):
        return prog(seq(prim("right")),
                       params=[{"name": "y", "type": "slot"}], name="b")

    def test_sequential(self):
        a, b = self.a(), self.b()
        out = mutate.compose(a, b, "seq")
        self.assertEqual(out["body"]["op"], "seq")
        self.assertEqual(len(out["body"]["items"]), 2)
        self.assertEqual([p["name"] for p in out["params"]], ["x", "y"])
        self.assertEqual(out["name"], "a+b")
        self.assertEqual(mutate.compose(a, b, "seq"), out)

    def test_conditional(self):
        a, b = self.a(), self.b()
        out = mutate.compose(a, b, "cond", guard=ground_guard())
        self.assertEqual(out["body"]["op"], "if")
        self.assertEqual(out["body"]["cond"], ground_guard())
        self.assertEqual(out["body"]["then"], a["body"])
        self.assertEqual(out["body"]["else"], b["body"])

    def test_conditional_default_guard_is_seeded(self):
        a, b = self.a(), self.b()
        self.assertEqual(mutate.compose(a, b, "cond", seed=3),
                         mutate.compose(a, b, "cond", seed=3))
        self.assertIn(mutate.compose(a, b, "cond", seed=3)["body"]["cond"],
                      mutate.DEFAULT_GUARDS)

    def test_leaves_inputs_alone(self):
        a, b = self.a(), self.b()
        before_a, before_b = copy.deepcopy(a), copy.deepcopy(b)
        mutate.compose(a, b, "seq")
        self.assertEqual((a, b), (before_a, before_b))

    def test_rejects_clashes_and_bad_modes(self):
        a = self.a()
        clash = prog(seq(prim()), params=[{"name": "x", "type": "int", "min": 0, "max": 1}])
        with self.assertRaises(program.ProgramError):
            mutate.compose(a, clash, "seq")
        with self.assertRaises(program.ProgramError):
            mutate.compose(a, self.b(), "zip")


if __name__ == "__main__":
    unittest.main(verbosity=2)
