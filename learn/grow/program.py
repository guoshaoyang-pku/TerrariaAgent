"""Typed JSON programs ("genomes") for the goal environment.

The format describes the primitives of mod/BossPilot/Learn/GoalEnv.cs (`Prim { Move, Vert,
Use }`, one primitive = one chunk = K ticks) with blocks (seq / if / loop_until), typed holes
(parameters) and generic context predicates.

Verified against GoalEnv.cs (see docs/growth_program_format.md):
  move  left=0, none=1, right=2          (Apply: controlLeft = Move==0, controlRight = Move==2)
  vert  none=0, tap=1, hold=2, down=3    (Apply: Vert==1 tap ticks 1-3, ==2 hold, ==3 controlDown)
  use   0 none; 1..8 dig, 9 tag tile, 10 stick cell; 11 pillar, 12 bridge, 13 wall;
        14 melee, 15 shot, 16 thrown     (Hand / PlaceCell / UseKind; NUse = 17)
  dir   0..7 = CostToGo.Moves = [(1,0),(-1,0),(0,1),(0,-1),(1,-1),(-1,-1),(1,1),(-1,1)]

A chunk's wire form in GoalEnv is a float triple (move, vert, use); an unassigned chunk is the
C# sentinel 255, sent as (-1, -1, -1). The packed int below is a lossless local encoding of that
triple (derived, inverse-tested), not a wire format GoalEnv itself reads -- a clear TODO.
"""
from __future__ import annotations

FORMAT = "terra-grow/1"

MOVES = ("left", "none", "right")
JUMPS = ("none", "tap", "hold", "down")
HANDS = ("pick", "block", "top", "melee", "shot", "thrown")
PROPS = ("dig", "place", "damage", "heal")
PLACE_MODES = ("pillar", "bridge", "wall")
STRIKE_HANDS = ("melee", "shot", "thrown")
PARAM_TYPES = ("int", "cell_offset", "slot")
CMPS = ("lt", "le", "gt", "ge", "eq", "ne", "below", "above")

MOVE_CODE = {"left": 0, "none": 1, "right": 2}
JUMP_CODE = {"none": 0, "tap": 1, "hold": 2, "down": 3}
# CostToGo.Moves, verified in mod/BossPilot/Learn/CostToGo.cs
DIRS = ((1, 0), (-1, 0), (0, 1), (0, -1), (1, -1), (-1, -1), (1, 1), (-1, 1))
PLACE_CODE = {"pillar": 11, "bridge": 12, "wall": 13}
STRIKE_CODE = {"melee": 14, "shot": 15, "thrown": 16}
N_USE = 17
SENTINEL = -1  # C# Prim Move=255 -> float -1 in the wire message (GoalEnv.Send)
_PACK_SPACE = 3 * 4 * N_USE  # 204 chunks-pairs; 255 stays free


class ProgramError(ValueError):
    """The program does not match the format."""


class EncodingError(ValueError):
    """The program is well-formed but cannot be compiled (unbound hole, control flow without
    a context, a cell offset that is not one of the eight moves)."""


# --------------------------------------------------------------------------- holes and constants

def _is_hole(x):
    return isinstance(x, dict) and "$param" in x


def _is_int(x):
    return isinstance(x, int) and not isinstance(x, bool)


def _is_num(x):
    return (isinstance(x, (int, float)) and not isinstance(x, bool))


def _params(program):
    out = {}
    for p in program.get("params", []) or []:
        out[p["name"]] = p
    return out


def _check_value(x, kind, params, where):
    """A constant or a hole of `kind` ("int", "cell_offset" or "slot")."""
    if _is_hole(x):
        name = x.get("$param")
        if name not in params:
            raise ProgramError(f"{where}: undeclared parameter {name!r}")
        if params[name].get("type") != kind:
            raise ProgramError(
                f"{where}: parameter {name!r} is {params[name].get('type')!r}, expected {kind!r}")
        return
    if kind == "int":
        if not _is_int(x):
            raise ProgramError(f"{where}: expected an int or an int hole, got {x!r}")
    elif kind == "num":
        if not _is_num(x):
            raise ProgramError(f"{where}: expected a number or an int hole, got {x!r}")
    elif kind == "cell_offset":
        if not (isinstance(x, dict) and set(x) == {"dx", "dy"}):
            raise ProgramError(f"{where}: expected a cell offset {{dx, dy}}, got {x!r}")
        _check_value(x["dx"], "int", params, where + ".dx")
        _check_value(x["dy"], "int", params, where + ".dy")
    elif kind == "slot":
        if not (_is_int(x) or isinstance(x, str)):
            raise ProgramError(f"{where}: expected a slot index, a slot name or a slot hole")
    else:  # pragma: no cover - internal misuse
        raise ProgramError(f"{where}: unknown value kind {kind!r}")


# --------------------------------------------------------------------------- validation

def validate(program):
    """Raise ProgramError unless `program` matches the format. Returns the program unchanged."""
    if not isinstance(program, dict):
        raise ProgramError("a program is a JSON object")
    if program.get("format") != FORMAT:
        raise ProgramError(f"format must be {FORMAT!r}, got {program.get('format')!r}")
    if "name" in program and not isinstance(program["name"], str):
        raise ProgramError("name must be a string")
    params = {}
    raw = program.get("params", []) or []
    if not isinstance(raw, list):
        raise ProgramError("params must be a list")
    for p in raw:
        if not isinstance(p, dict) or not isinstance(p.get("name"), str):
            raise ProgramError("every param needs a string name")
        if p["name"] in params:
            raise ProgramError(f"duplicate parameter {p['name']!r}")
        if p.get("type") not in PARAM_TYPES:
            raise ProgramError(f"parameter {p['name']!r}: type must be one of {PARAM_TYPES}")
        if p["type"] == "int":
            if not (_is_int(p.get("min", 0)) and _is_int(p.get("max", 0))):
                raise ProgramError(f"parameter {p['name']!r}: int bounds must be ints")
            if p.get("min", 0) > p.get("max", 0):
                raise ProgramError(f"parameter {p['name']!r}: min > max")
        params[p["name"]] = p
    if "body" not in program:
        raise ProgramError("a program needs a body")
    validate_block(program["body"], params, "body")
    return program


def validate_block(block, params, where):
    if not isinstance(block, dict) or "op" not in block:
        raise ProgramError(f"{where}: a block is an object with an op")
    op = block["op"]
    if op == "seq":
        items = block.get("items")
        if not isinstance(items, list):
            raise ProgramError(f"{where}: seq needs a list of items")
        for i, it in enumerate(items):
            validate_block(it, params, f"{where}.items[{i}]")
    elif op == "if":
        if "cond" not in block:
            raise ProgramError(f"{where}: if needs a cond")
        validate_condition(block["cond"], params, where + ".cond")
        if "then" not in block:
            raise ProgramError(f"{where}: if needs a then block")
        validate_block(block["then"], params, where + ".then")
        if "else" in block:
            validate_block(block["else"], params, where + ".else")
    elif op == "loop_until":
        if "cond" not in block:
            raise ProgramError(f"{where}: loop_until needs a cond")
        validate_condition(block["cond"], params, where + ".cond")
        if "body" not in block:
            raise ProgramError(f"{where}: loop_until needs a body")
        validate_block(block["body"], params, where + ".body")
        if "max_iters" not in block:
            raise ProgramError(f"{where}: loop_until needs max_iters (a finite bound)")
        _check_value(block["max_iters"], "int", params, where + ".max_iters")
        if _is_int(block["max_iters"]) and block["max_iters"] <= 0:
            raise ProgramError(f"{where}: max_iters must be positive")
    elif op == "prim":
        validate_prim(block, params, where)
    elif op == "base":
        # The base policy from here on: the C# Prim sentinel (Move=255 -> wire -1).
        pass
    else:
        raise ProgramError(f"{where}: unknown op {op!r}")


def validate_prim(block, params, where):
    move = block.get("move", "none")
    jump = block.get("jump", "none")
    if move not in MOVES:
        raise ProgramError(f"{where}: move must be one of {MOVES}, got {move!r}")
    if jump not in JUMPS:
        raise ProgramError(f"{where}: jump must be one of {JUMPS}, got {jump!r}")
    use = block.get("use")
    if use is not None:
        validate_use(use, params, where + ".use")


def validate_use(use, params, where):
    if not isinstance(use, dict):
        raise ProgramError(f"{where}: a use is an object with a kind")
    kind = use.get("kind")
    if kind == "none":
        return
    if "slot" in use:
        _check_value(use["slot"], "slot", params, where + ".slot")
    if kind == "dig":
        t = use.get("target")
        if t is None:
            raise ProgramError(f"{where}: dig needs a target")
        if _is_hole(t):
            _check_value(t, "cell_offset", params, where + ".target")
            return
        if not isinstance(t, dict):
            raise ProgramError(f"{where}: dig target must be an object")
        forms = [k for k in ("dir", "cell", "tag_tile", "stick") if k in t]
        if len(forms) != 1:
            raise ProgramError(f"{where}: dig target needs exactly one of dir/cell/tag_tile/stick")
        if "dir" in t:
            _check_value(t["dir"], "int", params, where + ".target.dir")
            if _is_int(t["dir"]) and not 0 <= t["dir"] <= 7:
                raise ProgramError(f"{where}: dig dir must be 0..7")
        elif "cell" in t:
            _check_value(t["cell"], "cell_offset", params, where + ".target.cell")
        else:
            marker = "tag_tile" if "tag_tile" in t else "stick"
            if t[marker] is not True:
                raise ProgramError(f"{where}: {marker} must be true")
    elif kind == "place":
        if use.get("mode") not in PLACE_MODES:
            raise ProgramError(f"{where}: place mode must be one of {PLACE_MODES}")
        if "dir" in use and use["dir"] not in MOVES:
            raise ProgramError(f"{where}: place dir must be one of {MOVES}")
    elif kind == "strike":
        if use.get("hand") not in STRIKE_HANDS:
            raise ProgramError(f"{where}: strike hand must be one of {STRIKE_HANDS}")
        entity = use.get("entity")
        if entity is not None and entity != {"nearest_hostile": True}:
            raise ProgramError(f"{where}: strike entity must be {{\"nearest_hostile\": true}}")
    else:
        raise ProgramError(f"{where}: unknown use kind {kind!r}")


def validate_condition(cond, params, where):
    if not isinstance(cond, dict):
        raise ProgramError(f"{where}: a condition is an object")
    if "and" in cond or "or" in cond:
        key = "and" if "and" in cond else "or"
        subs = cond[key]
        if not isinstance(subs, list) or not subs:
            raise ProgramError(f"{where}: {key} needs a non-empty list of conditions")
        for i, c in enumerate(subs):
            validate_condition(c, params, f"{where}.{key}[{i}]")
        return
    if "not" in cond:
        validate_condition(cond["not"], params, where + ".not")
        return
    pred = cond.get("pred")
    if pred == "grounded":
        return
    if pred in ("vel", "vel_sign"):
        if cond.get("axis") not in ("x", "y"):
            raise ProgramError(f"{where}: vel axis must be 'x' or 'y'")
        if pred == "vel_sign":
            if cond.get("sign") not in ("neg", "zero", "pos"):
                raise ProgramError(f"{where}: vel_sign sign must be neg/zero/pos")
        else:
            _check_cmp(cond, params, where)
            _check_value(cond.get("value"), "num", params, where + ".value")
        return
    if pred == "life":
        _check_cmp(cond, params, where)
        _check_value(cond.get("value"), "num", params, where + ".value")
        if "of_max" in cond and not isinstance(cond["of_max"], bool):
            raise ProgramError(f"{where}: life of_max must be a bool")
        return
    if pred == "tag":
        if cond.get("field") not in ("dx", "dy", "price", "ctg"):
            raise ProgramError(f"{where}: tag field must be dx/dy/price/ctg")
        _check_cmp(cond, params, where)
        _check_value(cond.get("value"), "num", params, where + ".value")
        return
    if pred == "has_item":
        if cond.get("property") not in PROPS:
            raise ProgramError(f"{where}: has_item property must be one of {PROPS}")
        if "hand" in cond and cond["hand"] not in HANDS:
            raise ProgramError(f"{where}: has_item hand must be one of {HANDS}")
        return
    if pred == "time_left":
        _check_cmp(cond, params, where)
        _check_value(cond.get("seconds"), "num", params, where + ".seconds")
        return
    raise ProgramError(f"{where}: unknown predicate {pred!r}")


def _check_cmp(cond, params, where):
    if cond.get("cmp") not in CMPS:
        raise ProgramError(f"{where}: cmp must be one of {CMPS}")


# --------------------------------------------------------------------------- compilation

def _resolve(x, bindings, where):
    """A constant or the value bound to a hole."""
    if _is_hole(x):
        name = x["$param"]
        if not bindings or name not in bindings:
            raise EncodingError(f"{where}: parameter {name!r} is not bound")
        return bindings[name]
    return x


def _as_int(v, where):
    if not _is_int(v):
        raise EncodingError(f"{where}: expected an int, got {v!r}")
    return v


def _as_num(v, where):
    if not _is_num(v):
        raise EncodingError(f"{where}: expected a number, got {v!r}")
    return v


def use_code(use, bindings=None):
    """The GoalEnv use code (0..16) of a use node."""
    if use is None:
        return 0
    kind = use.get("kind", "none")
    if kind == "none":
        return 0
    if kind == "dig":
        t = use["target"]
        if _is_hole(t):
            cell = _resolve(t, bindings, "dig.target")
            dx, dy = _as_int(cell["dx"], "dig.target.dx"), _as_int(cell["dy"], "dig.target.dy")
            dirs = _dir_index(dx, dy)
            return 1 + dirs
        if "tag_tile" in t:
            return 9
        if "stick" in t:
            return 10
        if "cell" in t:
            c = t["cell"]
            dx = _as_int(_resolve(c["dx"], bindings, "dig.cell.dx"), "dig.cell.dx")
            dy = _as_int(_resolve(c["dy"], bindings, "dig.cell.dy"), "dig.cell.dy")
            return 1 + _dir_index(dx, dy)
        d = _as_int(_resolve(t["dir"], bindings, "dig.dir"), "dig.dir")
        if not 0 <= d <= 7:
            raise EncodingError(f"dig.dir {d} is not 0..7")
        return 1 + d
    if kind == "place":
        return PLACE_CODE[use["mode"]]
    if kind == "strike":
        return STRIKE_CODE[use["hand"]]
    raise ProgramError(f"unknown use kind {kind!r}")


def _dir_index(dx, dy):
    try:
        return DIRS.index((dx, dy))
    except ValueError as e:
        raise EncodingError(
            f"cell offset ({dx},{dy}) is not one of the eight CostToGo.Moves "
            "(cell targets outside them are a TODO)") from e


def chunk_triple(block, bindings=None):
    """(move, vert, use) of a prim/base node. base -> the sentinel (-1, -1, -1)."""
    if block.get("op") == "base":
        return (-1, -1, -1)
    move = MOVE_CODE[block.get("move", "none")]
    vert = JUMP_CODE[block.get("jump", "none")]
    return (move, vert, use_code(block.get("use"), bindings))


def pack_chunk(move, vert, use):
    """One int per chunk. Sentinel (base policy) is -1, matching the wire's (-1,-1,-1)."""
    if move < 0:
        return SENTINEL
    return move + 3 * vert + 12 * use


def decode_chunk(code):
    """The inverse of pack_chunk, for tests and round-trips."""
    if code == SENTINEL:
        return (-1, -1, -1)
    if not 0 <= code < _PACK_SPACE:
        raise ValueError(f"{code} is not a chunk code")
    return (code % 3, (code // 3) % 4, code // 12)


def eval_condition(cond, ctx, bindings=None):
    """Evaluate a context predicate. `ctx` is a dict (see docs); generic, no names or tile ids."""
    if ctx is None:
        raise EncodingError("a condition needs a context")
    if "and" in cond:
        return all(eval_condition(c, ctx, bindings) for c in cond["and"])
    if "or" in cond:
        return any(eval_condition(c, ctx, bindings) for c in cond["or"])
    if "not" in cond:
        return not eval_condition(cond["not"], ctx, bindings)
    pred = cond["pred"]
    if pred == "grounded":
        return bool(ctx.get("grounded"))
    if pred == "vel_sign":
        v = ctx["velocity"][cond["axis"]]
        return v < 0 if cond["sign"] == "neg" else v > 0 if cond["sign"] == "pos" else v == 0
    if pred == "vel":
        v = ctx["velocity"][cond["axis"]]
        return _compare(cond["cmp"], v, _as_num(_resolve(cond["value"], bindings, "vel.value"), "vel.value"))
    if pred == "life":
        v = ctx["life"]
        if cond.get("of_max"):
            v = v / max(1, ctx.get("life_max", 1))
        return _compare(cond["cmp"], v, _as_num(_resolve(cond["value"], bindings, "life.value"), "life.value"))
    if pred == "tag":
        tag = ctx.get("tag")
        if tag is None:
            return False
        return _compare(cond["cmp"], tag[cond["field"]],
                        _as_num(_resolve(cond["value"], bindings, "tag.value"), "tag.value"))
    if pred == "has_item":
        return has_property(ctx, cond["property"], cond.get("hand"))
    if pred == "time_left":
        return _compare(cond["cmp"], ctx.get("time_left", 0.0),
                        _as_num(_resolve(cond["seconds"], bindings, "time_left.seconds"), "time_left.seconds"))
    raise ProgramError(f"unknown predicate {pred!r}")


def _compare(cmp, a, b):
    cmp = {"below": "lt", "above": "gt"}.get(cmp, cmp)
    return {"lt": a < b, "le": a <= b, "gt": a > b, "ge": a >= b,
            "eq": a == b, "ne": a != b}[cmp]


def has_property(ctx, prop, hand=None):
    """Does the inventory hold an item with a property, optionally in a given hand? Generic: the
    context either aggregates (`has`) or lists items (`inventory`)."""
    items = ctx.get("inventory")
    if items is not None:
        for it in items:
            if hand is not None and it.get("hand") != hand:
                continue
            props = it.get("props")
            if props is None:
                props = [k for k in PROPS if it.get(k)]
            if prop in props:
                return True
        return False
    if hand is not None:
        by = ctx.get("has_by_hand", {})
        if hand in by:
            return bool(by[hand].get(prop))
    return bool(ctx.get("has", {}).get(prop))


def _walk(node, ctx, bindings, out, limit):
    if limit is not None and len(out) >= limit:
        return
    op = node["op"]
    if op == "prim" or op == "base":
        out.append(chunk_triple(node, bindings))
        return
    if op == "seq":
        for it in node["items"]:
            _walk(it, ctx, bindings, out, limit)
            if limit is not None and len(out) >= limit:
                return
        return
    if op == "if":
        branch = node["then"] if eval_condition(node["cond"], ctx, bindings) else node.get("else")
        if branch is not None:
            _walk(branch, ctx, bindings, out, limit)
        return
    if op == "loop_until":
        n = _as_int(_resolve(node["max_iters"], bindings, "loop_until.max_iters"),
                    "loop_until.max_iters")
        for _ in range(n):
            if eval_condition(node["cond"], ctx, bindings):
                break
            _walk(node["body"], ctx, bindings, out, limit)
            if limit is not None and len(out) >= limit:
                return
        return
    raise ProgramError(f"unknown op {op!r}")


def iter_triples(program, ctx=None, bindings=None, max_chunks=None):
    """The (move, vert, use) triple of every chunk the program covers (bound by max_chunks)."""
    validate(program)
    out = []
    _walk(program["body"], ctx, bindings, out, max_chunks)
    return out


def encode(program, ctx=None, bindings=None, max_chunks=None):
    """Compile a program to a flat list of per-chunk ints (one per chunk covered).

    A program with if/loop_until needs `ctx`; a hole needs `bindings`. `max_chunks` truncates the
    rollout (GoalEnv candidates are C chunks; the rest is the base policy).
    """
    return [pack_chunk(*t) for t in iter_triples(program, ctx, bindings, max_chunks)]


def encode_triples(program, ctx=None, bindings=None, max_chunks=None):
    """The same chunks in GoalEnv's own (move, vert, use) form, sentinel (-1,-1,-1)."""
    return iter_triples(program, ctx, bindings, max_chunks)
