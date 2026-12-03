"""Growable code: a typed JSON program ("genome") for the goal environment.

The format packs the primitives of mod/BossPilot/Learn/GoalEnv.cs (`Prim { Move, Vert, Use }`)
into blocks with control flow and typed holes, and compiles a program to the flat chunks the
environment consumes. See docs/growth_program_format.md.
"""
try:  # imported as the package learn.grow
    from .program import *  # noqa: F401,F403
except ImportError:  # imported with learn/grow on sys.path
    from program import *  # noqa: F401,F403
