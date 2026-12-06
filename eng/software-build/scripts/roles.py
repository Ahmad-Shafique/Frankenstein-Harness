"""Map a host-verified, ranked model catalog to build roles. No provider API calls."""

import argparse
import json
import sys
from pathlib import Path


def selection(model, level):
    name = model["id"]
    levels = model["levels"]
    if (not isinstance(name, str) or not name.strip() or not isinstance(levels, list)
            or not levels or not all(isinstance(s, str) and s.strip() for s in levels)
            or len(set(levels)) != len(levels)):
        raise ValueError("Supply an actual model ID and distinct effort IDs, lowest first")
    ids = {s.casefold(): s for s in levels}
    if len(ids) != len(levels):
        raise ValueError("Ambiguous effort IDs")
    if level == "highest":
        choice = levels[-1]
    elif len(levels) == 3 and level == "medium":
        choice = levels[1]
    elif level in model:
        choice = model[level]
    elif level in ids:
        choice = ids[level]
    elif level == "medium":
        choice = levels[len(levels) // 2]
    else:
        middle = selection(model, "medium")["effort"]
        choice = levels[min(len(levels) - 1, levels.index(middle) + 1)]
    if choice not in levels:
        raise ValueError(f"Unsupported {level} mapping on {name}")
    if level == "high" and levels.index(choice) < levels.index(selection(model, "medium")["effort"]):
        raise ValueError("High must be at or above medium")
    if len(levels) > 1 and level != "highest" and choice.casefold() in ("low", "off", "none"):
        raise ValueError("Low effort does not satisfy this role")
    return {"model": name, "effort": choice, "fixed": len(levels) == 1}


def resolve(catalog, worker_effort="medium"):
    if worker_effort not in ("medium", "high"):
        raise ValueError("Choose medium or high for executors")
    planners = catalog["planners_best_first"]
    if not planners:
        raise ValueError("No authorized planning model")
    result = {"owner": selection(planners[0], "highest"),
              "strategist": selection(planners[0], "medium")}
    workers = catalog["workhorses_lowest_first"]
    if workers:
        result["launcher"] = selection(workers[0], "medium")
        result["executor"] = selection(workers[0], worker_effort)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog", type=Path)
    parser.add_argument("--executor", choices=("medium", "high"), default="medium")
    args = parser.parse_args()
    try:
        print(json.dumps(resolve(json.loads(args.catalog.read_text(encoding="utf-8-sig")),
                                 args.executor)))
    except (OSError, ValueError, TypeError, KeyError, IndexError) as error:
        print(json.dumps({"error": str(error)}), file=sys.stderr)
        sys.exit(1)
