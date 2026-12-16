# BuiltinVarProbe

Records what DM allows doing with each built-in type's vars, in BYOND and in OpenDream, so the two can be compared.

For each type below and each var name any of them has (from BYOND's reference, BYOND's runtime `vars` lists and
DMStandard), it generates small DM projects, builds and runs them, and records whether each of these works:

| | Probe | |
|---|---|---|
| **R** | `return X.v` | compile time, `X` typed as the type |
| **W** | `X.v = null` | |
| **Ds** / **Do** | `var/v` | on a subtype / on the type itself |
| **Os** / **Oo** | `v = null` | override, on a subtype / on the type itself |
| read | `X:v` | runtime, on a new instance, with a short description of the value |
| write | `X:v = X:v` | |
| in `vars` | `"v" in X.vars` | |

Types: `/datum`, `/atom`, `/atom/movable`, `/obj`, `/mob`, `/turf`, `/area`, `/image`, `/mutable_appearance`,
`/dm_filter` (at runtime once per filter type), `/icon`, `/sound`, `/matrix`, `/regex`, `/database`,
`/database/query`, `/exception`, `/generator`, `/particles`, `/savefile`, `/client` (compile time only: it needs a
connected client), `/world`, `/list`, `/alist`, `/callee`, `/vector`, `/pixloc`.

## Files

- `byond-516.1689.json`: BYOND 516.1689's results. Each type's most common row is stored once as `*default`, with
  `{v}` for the var's name in its messages; `compare.load()` expands it.
- `byond-516.1689.md`: the same results as a table per type, for reading.
- `probe.py`: runs the probes. `compare.py`: compares two results. `table.py`: renders a result as tables.

## Running it

Probing BYOND needs `dm.exe` and `dd.exe` (Windows). It takes about 30 seconds.

```
python Tools/BuiltinVarProbe/probe.py byond --out byond.json [--byond-bin "C:\Program Files (x86)\BYOND\bin"]
python Tools/BuiltinVarProbe/table.py byond.json byond.md
```

Probing OpenDream needs a built `bin/DMCompiler` and `bin/Content.Server`, and probes the names of a BYOND result:

```
python Tools/BuiltinVarProbe/probe.py opendream --names-from Tools/BuiltinVarProbe/byond-516.1689.json --out od.json
python Tools/BuiltinVarProbe/probe.py compare Tools/BuiltinVarProbe/byond-516.1689.json od.json --report report.md
```

`--keep` keeps the generated DM projects (their folder is printed).

## The report

`compare` first counts the differences that come from a general compiler rule rather than from one var, like
"overriding a var the type doesn't have is an error". Then it sorts the rest by what needs fixing:

1. **Declaration**: DMStandard declares the var on the wrong types, or declares it differently: constant, can't be set
   at compile time, or BYOND checks the values an override gives it.
2. **Runtime-only**: BYOND's runtime has the var on a type its compiler doesn't know it on (or the reverse), and
   OpenDream's compiler follows the runtime.
3. **Runtime**: the compilers agree, but reading or writing the var at runtime doesn't.
4. **OpenDream's own vars**, which BYOND has nowhere.

It also lists types created or listed differently, and default values that differ.

## Limits

- Overrides assign `null`, so many vars fail Os/Oo in BYOND because it checks the value ("bad number", "expected 1 or
  0"), not because they can't be overridden.
- A runtime write assigns back the value just read, so it shows whether the var can be written, not which values it
  takes.
- Values that depend on the machine or the moment (`world.address`, `world.realtime`, a savefile's name...) are
  recorded as their kind only.
- `new /atom` fails in BYOND ("bad loc"), so `/atom` has no runtime results there.
