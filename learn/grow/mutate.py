"""Mutation operators on growable-code programs (learn/grow/program.py).

Each operator is a pure function: it deep-copies its inputs, never writes them, and is
deterministic. `seed` only breaks choices the operator itself must make (compose's default
guard); splice/specialize with an explicit position are deterministic regardless.

  splice(program, fragment, position, seed=0)  insert a run of primitives at a block position
  specialize(program, guard, block_path)       wrap the block at a path in `if guard then ...`
  compose(a, b, mode, guard=None, seed=0)       sequential (seq) or conditional (if guard) join

A block path is a list of steps from the program body: an int indexes a seq's items, the
strings "then"/"else" enter an if. `[]` is the program body itself.
"""
from __future__ import annotations

import copy
import random

try:
    from .program import (ProgramError, validate, validate_block, validate_condition)
except ImportError:  # learn/grow on sys.path (unittest discover)
    from program import (ProgramError, validate, validate_block, validate_condition)

# Reproducible default guards for conditional composition (generic predicates only).
DEFAULT_GUARDS = (
    {"pred": "grounded"},
    {"pred": "vel", "axis": "y", "cmp": "ge", "value": 0},
    {"pred": "has_item", "property": "place"},
    {"pred": "time_left", "cmp": "gt", "seconds": 1},
)


def _program_params(program):
    return {p["name"]: p for p in program.get("params", []) or []}


def _position(position):
    if isinstance(position, dict):
        return list(position["path"]), position["index"]
    path, index = position
    return list(path), index


def _descend(node, path):
    """The node at `path` in a (copied) tree; validation of the path is the caller's job."""
    for step in path:
        if isinstance(step, int):
            node = node["items"][step]
        elif step in ("then", "else"):
            node = node[step]
        else:
            raise ProgramError(f"bad block-path step {step!r}")
    return node


def _fragment_items(fragment, params):
    if isinstance(fragment, dict):
        if fragment.get("op") != "seq":
            raise ProgramError("a splice fragment must be a seq block or a list of primitives")
        items = fragment["items"]
    elif isinstance(fragment, list):
        items = fragment
    else:
        raise ProgramError("a splice fragment must be a seq block or a list of primitives")
    for i, it in enumerate(items):
        if not isinstance(it, dict) or it.get("op") not in ("prim", "base"):
            raise ProgramError(f"fragment item {i} is not a primitive (control flow is not spliced)")
        validate_block(it, params, f"fragment[{i}]")
    return copy.deepcopy(items)


def splice(program, fragment, position, seed=0):
    """Insert `fragment` (a seq block or a list of primitives) into the seq at `position`."""
    validate(program)
    params = _program_params(program)
    items = _fragment_items(fragment, params)
    path, index = _position(position)
    if not 0 <= index <= 10 ** 9:
        raise ProgramError(f"splice index {index} is negative")
    out = copy.deepcopy(program)
    target = _descend(out["body"], path)
    if target.get("op") != "seq":
        raise ProgramError("splice position must name a seq block")
    if index > len(target["items"]):
        raise ProgramError(f"splice index {index} is past the end of the seq ({len(target['items'])})")
    target["items"][index:index] = items
    validate(out)
    return out


def specialize(program, guard, block_path):
    """Replace the block at `block_path` with `if guard then <block>` (no else)."""
    validate(program)
    params = _program_params(program)
    validate_condition(guard, params, "guard")
    out = copy.deepcopy(program)
    path = list(block_path)
    if not path:
        out["body"] = {"op": "if", "cond": copy.deepcopy(guard), "then": out["body"]}
    else:
        parent = _descend(out["body"], path[:-1])
        step = path[-1]
        if isinstance(step, int):
            old = parent["items"][step]
            parent["items"][step] = {"op": "if", "cond": copy.deepcopy(guard), "then": old}
        elif step in ("then", "else"):
            old = parent[step]
            parent[step] = {"op": "if", "cond": copy.deepcopy(guard), "then": old}
        else:
            raise ProgramError(f"bad block-path step {step!r}")
    validate(out)
    return out


def compose(a, b, mode, guard=None, seed=0):
    """Join two programs: mode "seq" runs a then b; mode "cond" runs a if `guard` else b.

    With mode "cond" and no guard, a guard is chosen from DEFAULT_GUARDS by `seed`, so the
    function stays deterministic and pure.
    """
    validate(a)
    validate(b)
    if a.get("format") != b.get("format"):
        raise ProgramError("compose needs programs of the same format")
    params = _program_params(a)
    for name in _program_params(b):
        if name in params:
            raise ProgramError(f"compose parameter name clash: {name!r}")
    if mode not in ("seq", "cond"):
        raise ProgramError("compose mode must be 'seq' or 'cond'")
    if mode == "cond" and guard is None:
        guard = DEFAULT_GUARDS[random.Random(seed).randrange(len(DEFAULT_GUARDS))]
    if guard is not None:
        validate_condition(guard, {**_program_params(a), **_program_params(b)}, "guard")
    body = (
        {"op": "seq", "items": [copy.deepcopy(a["body"]), copy.deepcopy(b["body"])]}
        if mode == "seq"
        else {"op": "if", "cond": copy.deepcopy(guard),
              "then": copy.deepcopy(a["body"]), "else": copy.deepcopy(b["body"])}
    )
    out = {
        "format": a["format"],
        "name": f"{a.get('name', 'a')}+{b.get('name', 'b')}",
        "params": copy.deepcopy(a.get("params", []) or []) + copy.deepcopy(b.get("params", []) or []),
        "body": body,
    }
    validate(out)
    return out
