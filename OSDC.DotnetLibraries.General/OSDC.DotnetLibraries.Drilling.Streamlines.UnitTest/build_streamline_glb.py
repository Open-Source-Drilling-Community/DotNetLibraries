"""Writes the streamline view as one GLB file, for Blender or any glTF viewer.

    python build_streamline_view.py     # first, if the data has changed
    python build_streamline_glb.py
    python build_streamline_glb.py --max-dls 10              # only paths turning at most 10 deg/30 m
    python build_streamline_glb.py --max-dls 10 --window 120 # the same, read over 120 m stations
    python build_streamline_glb.py --faults [...]            # the scene solved with the faults as well
    python build_streamline_glb.py --bundles [...]           # the faulted scene, one node per bundle
    python build_streamline_glb.py ... --tubes               # streamlines as thin tubes, not lines
    python build_streamline_glb.py --corridors [...]         # the corridors: envelopes and medians
    python build_streamline_glb.py --routes [...]            # the corridors grouped into routes, opaque and
                                                             # coloured by route
    python build_streamline_glb.py --routes --realizations [...]  # with the realizations drawn from them, the
                                                                  # envelopes then see-through
    python build_streamline_glb.py --final [...]             # the routes after the fault post-processing: the
                                                             # trimmed corridors, less those a route gives up to
                                                             # pass a fault by (--route-share, default 25 %)
    python build_streamline_glb.py --corridors --min-room 5 --max-obliquity 10 [...]
                                       # only corridors with 5 m of room whose worst fault crossing is at
                                       # most 10 deg off square (a path or corridor crossing no fault passes)
    python build_streamline_glb.py --bundles --min-bundle-share 6   # only bundles holding >= 6 % of their
                                                                    # alternative's paths, as on the page

Lines are the light way to carry thousands of paths, but many viewers do not colour them: Blender imports
a line as loose edges and draws them in its own wire colour whatever the material says. With --tubes each
streamline is a thin square tube instead, a surface every viewer colours from its material, at the cost
of a larger file.

Reads streamline-view/ullrigg-streamlines.json and writes streamline-view/ullrigg-streamlines.glb, or the
same names in streamline-faults-view/ with --faults, where the faults are added as surfaces: solid when a
path in the file goes through them, translucent when they only steer the flow.
Axes are the view's: x east, y up, z south, in metres from the cluster's wellhead, with y = -vertical
depth so the ground is at y = 91.2. Every streamline is included; the curvature filter is the page's,
not the file's, but each case node carries the worst-turn values of its paths in its extras.
"""

import argparse, io, json, os, struct
import numpy as np

options = argparse.ArgumentParser(description=__doc__.splitlines()[0])
options.add_argument("--max-dls", type=float, default=None,
                     help="keep only paths whose sharpest turn is at most this, deg/30 m")
options.add_argument("--window", type=int, choices=(30, 120), default=30,
                     help="the station length the turn is read over (default 30 m, the usual DLS)")
options.add_argument("--faults", action="store_true",
                     help="export the scene solved with the faults as well (streamline-faults-view/)")
options.add_argument("--min-bundle-share", type=float, default=None,
                     help="with --bundles, keep only bundles holding at least this share of their "
                          "alternative's paths, per cent, counted on the bundle's full size")
options.add_argument("--min-room", type=float, default=None,
                     help="with --corridors, keep only corridors with at least this much room around the median, m")
options.add_argument("--max-obliquity", type=float, default=None,
                     help="keep only paths or corridors whose worst fault crossing is at most this far off "
                          "square, degrees; one crossing no fault passes")
options.add_argument("--tubes", action="store_true",
                     help="write each streamline as a thin tube, so that every viewer shows its colour")
options.add_argument("--final", action="store_true",
                     help="export the final routes (streamline-final-view/): trimmed corridors, less those each "
                          "route gives up to pass a fault the rest of it passes by")
options.add_argument("--route-share", type=float, default=25.0,
                     help="with --final, the most of a route's paths that may be given up to pass faults by, per "
                          "cent (default 25, as FaultRouteAvoidance.DefaultRouteShareLimit)")
options.add_argument("--routes", action="store_true",
                     help="export the routes (streamline-routes-view/): per route, the corridors that pass the "
                          "filters and the realizations drawn from them, coloured by route")
options.add_argument("--realizations", action="store_true",
                     help="with --routes, add the realizations drawn from each route, and draw the envelopes "
                          "see-through so that they show")
options.add_argument("--corridors", action="store_true",
                     help="export the corridors the bundles became (streamline-corridors-view/): each as its "
                          "envelope and its median; --max-dls applies to the median, --min-bundle-share to "
                          "the bundle it came from")
options.add_argument("--bundles", action="store_true",
                     help="export the bundled faulted scene, one node per bundle (streamline-bundles-view/)")
arguments = options.parse_args()
if arguments.final:
    arguments.routes = True
if arguments.routes:
    arguments.corridors = True
if arguments.corridors:
    arguments.bundles = True
if arguments.bundles:
    arguments.faults = True
key_of_window = "c" + str(arguments.window)

here = os.path.dirname(os.path.abspath(__file__))
folder = os.path.join(here, "streamline-final-view" if arguments.final
                      else "streamline-routes-view" if arguments.routes
                      else "streamline-corridors-view" if arguments.corridors
                      else "streamline-bundles-view" if arguments.bundles
                      else "streamline-faults-view" if arguments.faults else "streamline-view")
data = json.load(io.open(os.path.join(folder, "ullrigg-streamlines.json"), encoding="utf-8"))


# each path's bundle as a share of its alternative's paths, which is what the smallest-bundle filter tests
for one in data["cases"]:
    sizes = one.get("bundleSizes", [])
    total = len(one["streamlines"])
    for s in one["streamlines"]:
        b = s.get("b", -1)
        s["_share"] = 100.0 * sizes[b] / total if 0 <= b < len(sizes) and total else 100.0
    for c in one.get("corridors", []):
        b = c.get("bundle", -1)
        c["_share"] = 100.0 * sizes[b] / total if 0 <= b < len(sizes) and total else 100.0


def decimal(value):
    """one decimal, written with a comma: some glTF loaders strip full stops from node names, which turned
    "room 5.0 m" into "room 50 m"; the exact values are in each node's extras"""
    return format(value, ".1f").replace(".", ",")


def to_scene(points):
    """north, east, vertical-down -> x east, y up, z south"""
    p = np.asarray(points, dtype=np.float64).reshape(-1, 3)
    return np.stack([p[:, 1], -p[:, 2], -p[:, 0]], axis=1)


def srgb(hex_colour):
    """a CSS colour as a linear glTF base colour"""
    c = [int(hex_colour[i:i + 2], 16) / 255.0 for i in (1, 3, 5)]
    return [x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c]


# ---- the glTF document and its single binary buffer ---------------------------------------------------
gltf = {"asset": {"version": "2.0", "generator": "OSDC build_streamline_glb.py"},
        "extensionsUsed": ["KHR_materials_unlit"],
        "scene": 0, "scenes": [{"name": "Ullrigg streamlines", "nodes": []}],
        "nodes": [], "meshes": [], "materials": [], "accessors": [], "bufferViews": []}
blob = bytearray()


def add_view(array, target):
    global blob
    while len(blob) % 4:
        blob += b"\0"
    raw = array.tobytes()
    gltf["bufferViews"].append({"buffer": 0, "byteOffset": len(blob), "byteLength": len(raw), "target": target})
    blob += raw
    return len(gltf["bufferViews"]) - 1


def add_accessor(array, kind, target, with_bounds=False):
    array = np.ascontiguousarray(array)
    component = {np.dtype(np.float32): 5126, np.dtype(np.uint32): 5125}[array.dtype]
    accessor = {"bufferView": add_view(array, target), "componentType": component,
                "count": int(array.shape[0]), "type": kind}
    if with_bounds:
        accessor["min"] = array.min(axis=0).tolist()
        accessor["max"] = array.max(axis=0).tolist()
    gltf["accessors"].append(accessor)
    return len(gltf["accessors"]) - 1


def add_material(name, hex_colour, unlit=False, alpha=1.0, double=False):
    m = {"name": name, "pbrMetallicRoughness": {"baseColorFactor": srgb(hex_colour) + [alpha],
                                                "metallicFactor": 0.0, "roughnessFactor": 0.85},
         "doubleSided": double}
    if alpha < 1.0:
        m["alphaMode"] = "BLEND"
    if unlit:
        m["extensions"] = {"KHR_materials_unlit": {}}
    gltf["materials"].append(m)
    return len(gltf["materials"]) - 1


def add_node(name, mesh=None, children=None, extras=None):
    node = {"name": name}
    if mesh is not None:
        node["mesh"] = mesh
    if children:
        node["children"] = children
    if extras:
        node["extras"] = extras
    gltf["nodes"].append(node)
    return len(gltf["nodes"]) - 1


def vertex_normals(positions, triangles):
    normals = np.zeros_like(positions)
    a, b, c = positions[triangles[:, 0]], positions[triangles[:, 1]], positions[triangles[:, 2]]
    face = np.cross(b - a, c - a)
    for k in range(3):
        np.add.at(normals, triangles[:, k], face)
    length = np.linalg.norm(normals, axis=1, keepdims=True)
    return normals / np.where(length > 0, length, 1)


def add_surface(name, positions, triangles, material):
    positions = positions.astype(np.float32)
    normals = vertex_normals(positions.astype(np.float64), triangles).astype(np.float32)
    mesh = {"name": name, "primitives": [{
        "attributes": {"POSITION": add_accessor(positions, "VEC3", 34962, True),
                       "NORMAL": add_accessor(normals, "VEC3", 34962)},
        "indices": add_accessor(triangles.astype(np.uint32).reshape(-1), "SCALAR", 34963),
        "material": material, "mode": 4}]}
    gltf["meshes"].append(mesh)
    return len(gltf["meshes"]) - 1


def add_lines(name, positions, segments, material):
    mesh = {"name": name, "primitives": [{
        "attributes": {"POSITION": add_accessor(positions.astype(np.float32), "VEC3", 34962, True)},
        "indices": add_accessor(segments.astype(np.uint32).reshape(-1), "SCALAR", 34963),
        "material": material, "mode": 1}]}
    gltf["meshes"].append(mesh)
    return len(gltf["meshes"]) - 1


def loft(rings):
    """quads between matching points of consecutive rings of equal size, as triangles"""
    n = len(rings[0])
    tris = []
    for k in range(1, len(rings)):
        for s in range(n):
            a, b = (k - 1) * n + s, (k - 1) * n + (s + 1) % n
            c, d = k * n + s, k * n + (s + 1) % n
            tris += [(a, c, b), (b, c, d)]
    return np.vstack(rings), np.array(tris, dtype=np.int64)


def align_ring(previous, ring):
    """the ring turned, and reversed if need be, to best match the one before it, so that the skin
    joining them does not twist where the volume's frame flips near vertical"""
    n = len(ring)
    a = previous - previous.mean(axis=0)
    b = ring - ring.mean(axis=0)
    best, order = None, None
    for flip in (False, True):
        for shift in range(n):
            index = [(shift - i) % n if flip else (i + shift) % n for i in range(n)]
            error = ((a - b[index]) ** 2).sum()
            if best is None or error < best:
                best, order = error, index
    return ring[order]


def tube(points, radius=3.5, sides=8):
    """a tube along a polyline, framed by parallel transport so that it does not twist either"""
    points = np.asarray(points, dtype=np.float64)
    keep = np.r_[True, np.linalg.norm(np.diff(points, axis=0), axis=1) > 1e-6]
    points = points[keep]
    tangents = np.gradient(points, axis=0)
    tangents /= np.linalg.norm(tangents, axis=1, keepdims=True)
    helper = np.array([0.0, 1.0, 0.0]) if abs(tangents[0][1]) < 0.9 else np.array([1.0, 0.0, 0.0])
    normal = np.cross(tangents[0], helper)
    normal /= np.linalg.norm(normal)
    angles = 2 * np.pi * np.arange(sides) / sides
    rings = []
    for i, t in enumerate(tangents):
        normal = normal - np.dot(normal, t) * t
        normal /= np.linalg.norm(normal)
        binormal = np.cross(t, normal)
        rings.append(points[i] + radius * (np.outer(np.cos(angles), normal) + np.outer(np.sin(angles), binormal)))
    return loft(rings)


# ---- materials --------------------------------------------------------------------------------------
wellbore = add_material("Uncertainty volume 99 %", "#8c929a", double=True)
target = add_material("Target", "#2b8a57", alpha=0.35, double=True)
lines_of = {0: add_material("Slot re-entry paths", "#2462a6", unlit=True),
            1: add_material("U3 sidetrack paths", "#c25e1c", unlit=True)}
tube_of = {0: add_material("Slot re-entry, gentlest path", "#2462a6"),
           1: add_material("U3 sidetrack, gentlest path", "#c25e1c")}
# the bundle colours of the page, in the same fixed order: per target, the bundles of both alternatives
# ranked together by size, the eight largest in these, the rest in grey
BUNDLE_COLOURS = ["#2a78d6", "#eb6834", "#1baf7a", "#eda100", "#e87ba4", "#008300", "#6250d6", "#e34948"]
bundle_material = {}


def material_of_slot(slot):
    if slot not in bundle_material:
        bundle_material[slot] = add_material("Bundle colour " + str(slot) if slot else "Smaller bundles",
                                             BUNDLE_COLOURS[slot - 1] if slot else "#a3abb4", unlit=True)
    return bundle_material[slot]


corridor_materials, median_materials = {}, {}


def corridor_material(slot):
    if slot not in corridor_materials:
        corridor_materials[slot] = add_material(
            "Corridor, bundle colour " + str(slot) if slot else "Corridor, smaller bundles",
            BUNDLE_COLOURS[slot - 1] if slot else "#a3abb4", alpha=1.0 if slot else 0.18, double=True)
    return corridor_materials[slot]


route_envelope_materials, route_path_materials = {}, {}


def route_envelope_material(slot):
    # opaque, unless the realizations are in the file and have to show through
    if slot not in route_envelope_materials:
        see_through = arguments.realizations
        route_envelope_materials[slot] = add_material(
            "Corridor of route colour " + str(slot) if slot else "Corridor of a smaller route",
            BUNDLE_COLOURS[slot - 1] if slot else "#a3abb4",
            alpha=(0.3 if slot else 0.15) if see_through else 1.0, double=True)
    return route_envelope_materials[slot]


def route_path_material(slot):
    if slot not in route_path_materials:
        route_path_materials[slot] = add_material(
            "Realization of route colour " + str(slot) if slot else "Realization of a smaller route",
            BUNDLE_COLOURS[slot - 1] if slot else "#a3abb4", unlit=True)
    return route_path_materials[slot]


def median_material(slot):
    if slot not in median_materials:
        hex_colour = BUNDLE_COLOURS[slot - 1] if slot else "#a3abb4"
        dark = "#" + "".join("%02x" % int(int(hex_colour[i:i + 2], 16) * 0.55) for i in (1, 3, 5))
        median_materials[slot] = add_material("Median, bundle colour " + str(slot) if slot else "Median, smaller bundles",
                                              dark)
    return median_materials[slot]


fault_crossed = add_material("Fault, gone through by a path in this file", "#8a6a3f", double=True)
fault_steering = add_material("Fault, steering the flow only", "#8a6a3f", alpha=0.18, double=True)


def qualifies(s):
    """what the route-level step weighs: room, turn and bundle size, before any fault is considered"""
    return ((arguments.max_dls is None or s[key_of_window] <= arguments.max_dls)
            and (arguments.min_bundle_share is None or not arguments.bundles
                 or s["_share"] >= arguments.min_bundle_share)
            and (arguments.min_room is None or "room" not in s or s["room"] >= arguments.min_room))


def keeps(s):
    if s.get("_given_up"):
        return False
    worst_crossing = max([f[1] for f in s.get("faults", [])] or [0])
    return ((arguments.max_dls is None or s[key_of_window] <= arguments.max_dls)
            and (arguments.min_bundle_share is None or not arguments.bundles
                 or s["_share"] >= arguments.min_bundle_share)
            and (arguments.min_room is None or "room" not in s or s["room"] >= arguments.min_room)
            and (arguments.max_obliquity is None or worst_crossing <= arguments.max_obliquity))


def resample_stick(stick, count=12):
    stick = np.asarray(stick, dtype=np.float64)
    along = np.r_[0.0, np.cumsum(np.linalg.norm(np.diff(stick, axis=0), axis=1))]
    if not along[-1] > 0:
        return None
    wanted = np.linspace(0.0, along[-1], count)
    return np.stack([np.interp(wanted, along, stick[:, a]) for a in range(3)], axis=1)

# ---- the wells ----------------------------------------------------------------------------------------
well_nodes = []
for well in data["wells"]:
    rings = [to_scene(r) for r in well["rings"] if len(r) >= 3]
    n = len(rings[0])
    rings = [r for r in rings if len(r) == n]
    aligned = [rings[0]]
    for r in rings[1:]:
        aligned.append(align_ring(aligned[-1], r))
    positions, triangles = loft(aligned)
    well_nodes.append(add_node(well["name"] + " uncertainty, 99 %",
                               add_surface(well["name"], positions, triangles, wellbore)))
roots = [add_node("Existing wells", children=well_nodes)]

# ---- the route-level fault step, the same choice as FaultRouteAvoidance.Choose -------------------------
# Per route, among the corridors that qualify: the faults some of them cross, cheapest first by the share
# of the route's paths they would cost, given up while the total stays within the budget. A fault every
# qualifying corridor crosses is kept for the crossing-angle filter to judge.
avoidance = {}
if arguments.final:
    for one in data["cases"]:
        by_route = {}
        for c in one.get("corridors", []):
            c["_given_up"] = []
            if qualifies(c):
                by_route.setdefault(c["route"], []).append(c)
        for r, corridors in by_route.items():
            total = sum(c.get("weight", c["members"]) for c in corridors)
            crossers = {}
            for i, c in enumerate(corridors):
                for name, angle in c.get("faults", []):
                    crossers.setdefault(name, set()).add(i)
            faults = sorted(((sum(corridors[i].get("weight", corridors[i]["members"]) for i in by) / total, name, by)
                             for name, by in crossers.items()), key=lambda f: (f[0], f[1]))
            excluded, given, avoided = set(), 0.0, []
            for share, name, by in faults:
                more = sum(corridors[i].get("weight", corridors[i]["members"]) for i in by if i not in excluded)
                if len(by) == len(corridors) or (given + more) / total > arguments.route_share / 100.0:
                    continue
                excluded |= by
                given += more
                avoided.append(name)
            for i in excluded:
                names = {f[0] for f in corridors[i].get("faults", [])}
                corridors[i]["_given_up"] = [n for n in avoided if n in names]
            avoidance[(one["name"], r)] = (avoided, given / total if total else 0.0)
            if avoided:
                print("  %s route %d passes %s by giving up %.0f %% of its paths"
                      % (one["name"], r + 1, ", ".join(avoided), 100 * given / total))

# ---- the faults: the ruled surface between consecutive sticks ------------------------------------------
if data.get("faults"):
    crossed = set()
    for one in data["cases"]:
        for s in (one.get("corridors", []) if arguments.corridors else one["streamlines"]):
            if keeps(s):
                crossed.update(f[0] for f in s.get("faults", []))
    fault_nodes = []
    for fault in data["faults"]:
        sticks = [resample_stick(stick) for stick in fault["pillars"] if len(stick) > 1]
        sticks = [to_scene(stick) for stick in sticks if stick is not None]
        if len(sticks) < 2:
            continue
        n = len(sticks[0])
        tris = []
        for k in range(len(sticks) - 1):
            for j in range(n - 1):
                a, b = k * n + j, (k + 1) * n + j
                tris += [(a, b, b + 1), (a, b + 1, a + 1)]
        gone_through = fault["name"] in crossed
        fault_nodes.append(add_node(fault["name"] + (", gone through" if gone_through else ", steering only"),
                                    add_surface(fault["name"], np.vstack(sticks), np.array(tris, dtype=np.int64),
                                                fault_crossed if gone_through else fault_steering)))
    roots.append(add_node("Faults", children=fault_nodes))

# ---- the two solution spaces, each with its two alternatives ----------------------------------------
titles = {"0": "Vertical entry (0 deg)", "85": "Steep entry (85 deg)"}
for key in ("0", "85"):
    pair = [c for c in data["cases"] if str(c["inclination"]) == key]
    if not pair:
        continue
    children = []
    slot_of = {}
    if arguments.bundles:
        ranked = [(size, one["parent"] is not None, b, id(one)) for one in pair
                  for b, size in enumerate(one.get("bundleSizes", []))]
        ranked.sort(key=lambda r: (-r[0], r[1], r[2]))
        for rank, (size, side, b, who) in enumerate(ranked):
            slot_of[(who, b)] = rank + 1 if rank < 8 else 0
    route_slot = {}
    if arguments.routes:
        weights = {}
        for one in pair:
            for c in one.get("corridors", []):
                which = (id(one), c["route"])
                weights[which] = weights.get(which, 0) + c.get("weight", c["members"])
        ranked = sorted(weights.items(), key=lambda kv: (-kv[1], kv[0][1]))
        for rank, (which, weight) in enumerate(ranked):
            route_slot[which] = rank + 1 if rank < 8 else 0
    for one in sorted(pair, key=lambda c: c["parent"] is not None):
        alternative = 1 if one["parent"] else 0
        label = (one["parent"] + " sidetrack") if one["parent"] else "Slot re-entry"
        if arguments.routes:
            corridors = [c for c in one.get("corridors", []) if keeps(c)]
            routes = sorted({c["route"] for c in one.get("corridors", [])},
                            key=lambda r: (route_slot.get((id(one), r), 0) or 99, r))
            route_nodes = []
            for r in routes:
                members = [c for c in corridors if c["route"] == r]
                slot = route_slot.get((id(one), r), 0)
                if not members:
                    route_nodes.append(add_node(label + " route " + str(r + 1) + ", no corridor within the filters",
                                                extras={"route": r + 1, "colourSlot": slot}))
                    continue
                nodes = []
                for c in members:
                    rings = [to_scene(x) for x in c["rings"]]
                    n = len(rings[0])
                    rings = [x for x in rings if len(x) == n]
                    positions, triangles = loft(rings)
                    spine = tube(to_scene(c["median"]), radius=1.5, sides=6)
                    name = (label + " route " + str(r + 1) + " bundle " + str(c["bundle"] + 1)
                            + ", room " + decimal(c["room"]) + " m")
                    nodes.append(add_node(name, children=[
                        add_node("Envelope", add_surface(name + " envelope", positions, triangles,
                                                         route_envelope_material(slot))),
                        add_node("Median, " + decimal(c["c120"]) + " deg/30 m over 120 m",
                                 add_surface(name + " median", spine[0], spine[1], median_material(slot)))],
                        extras={"route": r + 1, "bundle": c["bundle"] + 1, "members": c["members"],
                                "weight": c.get("weight", c["members"]), "roomM": c["room"],
                                "medianTurn30m": c["c30"], "medianTurn120m": c["c120"], "unit": "deg/30 m",
                                "faults": c.get("faults", []), "colourSlot": slot}))
                # the realizations drawn from the corridors that pass, which is what the route would hand out
                positions, triangles, offset, count = [], [], 0, 0
                for c in members:
                    for d in c.get("draws", []):
                        pts = to_scene(d)
                        if len(pts) < 2:
                            continue
                        ring_points, ring_triangles = tube(pts, radius=1.2, sides=4)
                        positions.append(ring_points)
                        triangles.append(ring_triangles + offset)
                        offset += len(ring_points)
                        count += 1
                if count and arguments.realizations:
                    nodes.append(add_node("Realizations, " + str(count),
                                          add_surface(label + " route " + str(r + 1) + " realizations",
                                                      np.vstack(positions), np.vstack(triangles),
                                                      route_path_material(slot))))
                avoided, given = avoidance.get((one["name"], r), ([], 0.0))
                short = [n.split("_")[1] if "_" in n else n for n in avoided]
                route_nodes.append(add_node(label + " route " + str(r + 1) + ", " + str(len(members)) + " corridors"
                                            + (", passes " + " and ".join(short) + " by giving up "
                                               + decimal(100 * given) + " %" if avoided else "")
                                            + ("" if slot else " (grey)"), children=nodes,
                                            extras={"route": r + 1, "corridors": len(members), "colourSlot": slot,
                                                    "realizations": count if arguments.realizations else 0,
                                                    "faultsPassedBy": avoided,
                                                    "pathsGivenUpPercent": round(100 * given, 1)}))
            children.append(add_node(label + ", " + str(len(routes)) + " routes", children=route_nodes,
                                     extras={"launched": one["launched"], "reached": len(one["streamlines"])}))
            continue
        if arguments.corridors:
            corridors = one.get("corridors", [])
            parts = {}
            for c in corridors:
                parts[c["bundle"]] = parts.get(c["bundle"], 0) + 1
            seen = {}
            nodes = []
            for c in corridors:
                seen[c["bundle"]] = seen.get(c["bundle"], 0) + 1
                if not keeps(c):
                    continue
                slot = slot_of.get((id(one), c["bundle"]), 0)
                name = (label + " bundle " + str(c["bundle"] + 1)
                        + (" part " + str(seen[c["bundle"]]) + " of " + str(parts[c["bundle"]])
                           if parts[c["bundle"]] > 1 else "")
                        + ", room " + decimal(c["room"]) + " m" + ("" if slot else " (grey)"))
                rings = [to_scene(r) for r in c["rings"]]
                n = len(rings[0])
                rings = [r for r in rings if len(r) == n]
                positions, triangles = loft(rings)
                envelope = add_node("Envelope", add_surface(name + " envelope", positions, triangles,
                                                            corridor_material(slot)))
                spine = tube(to_scene(c["median"]), radius=1.5, sides=6)
                median = add_node("Median, " + decimal(c["c120"]) + " deg/30 m over 120 m",
                                  add_surface(name + " median", spine[0], spine[1], median_material(slot)))
                nodes.append(add_node(name, children=[envelope, median], extras={
                    "bundle": c["bundle"] + 1, "bundleSize": one["bundleSizes"][c["bundle"]],
                    "members": c["members"], "route": c["route"] + 1, "roomM": c["room"],
                    "medianTurn30m": c["c30"], "medianTurn120m": c["c120"], "unit": "deg/30 m",
                    "faults": c.get("faults", []), "trimmedFrom": c.get("trimmed", []),
                    "colourSlot": slot}))
            children.append(add_node(label + ", " + str(len(nodes)) + " of " + str(len(corridors)) + " corridors",
                                     children=nodes, extras={"launched": one["launched"],
                                                             "reached": len(one["streamlines"])}))
            continue
        kept = [s for s in one["streamlines"] if keeps(s)]
        if not kept:
            # said in the tree rather than left out, so that an empty alternative reads as an answer
            children.append(add_node(label + ", no path within " + format(arguments.max_dls, "g")
                                     + " deg/30 m over " + str(arguments.window) + " m stations",
                                     extras={"launched": one["launched"], "reached": len(one["streamlines"]),
                                             "kept": 0}))
            continue
        def line_node(name, members, material, extras=None):
            chunks, segments, start = [], [], 0
            for s in members:
                pts = to_scene(s["p"])
                chunks.append(pts)
                idx = np.arange(start, start + len(pts) - 1)
                segments.append(np.stack([idx, idx + 1], axis=1))
                start += len(pts)
            info = {"worstTurn30m": [s["c30"] for s in members],
                    "worstTurn120m": [s["c120"] for s in members],
                    "worstFaultCrossingDeg": [max([f[1] for f in s.get("faults", [])] or [0]) for s in members],
                    "unit": "deg/30 m, per path in the order the line segments are stored"}
            info.update(extras or {})
            if arguments.tubes:
                # every other point, 30 m apart, and the last one, so that the path still ends on the target
                positions, triangles, offset = [], [], 0
                for s in members:
                    pts = to_scene(s["p"])
                    pts = np.vstack([pts[::2], pts[-1:]]) if len(pts) % 2 == 0 else pts[::2]
                    if len(pts) < 2:
                        continue
                    ring_points, ring_triangles = tube(pts, radius=1.5, sides=4)
                    positions.append(ring_points)
                    triangles.append(ring_triangles + offset)
                    offset += len(ring_points)
                return add_node(name, add_surface(name, np.vstack(positions), np.vstack(triangles), material),
                                extras=info)
            return add_node(name, add_lines(name, np.vstack(chunks), np.vstack(segments), material), extras=info)

        if arguments.bundles:
            # one node per bundle that still has a path after the filter, largest first
            bundle_nodes = []
            for b, size in enumerate(one.get("bundleSizes", [])):
                members = [s for s in kept if s.get("b") == b]
                if not members:
                    continue
                slot = slot_of.get((id(one), b), 0)
                bundle_nodes.append(line_node(
                    label + " bundle " + str(b + 1) + ", " + str(len(members))
                    + (" of " + str(size) if len(members) != size else "") + " paths"
                    + ("" if slot else " (grey)"),
                    members, material_of_slot(slot),
                    {"bundle": b + 1, "bundleSize": size, "colourSlot": slot}))
            paths = add_node(label + ", " + str(len(kept)) + " paths in " + str(len(bundle_nodes)) + " bundles",
                             children=bundle_nodes)
        else:
            paths = line_node(label + ", " + str(len(kept)) + " paths", kept, lines_of[alternative])
        tubes = []
        for window, title in (("c30", "30 m"), ("c120", "120 m")):
            best = min(kept, key=lambda s: s[window])
            positions, triangles = tube(to_scene(best["p"]))
            tubes.append(add_node("Gentlest over " + title + " stations, " + decimal(best[window]) + " deg/30 m",
                                  add_surface(label + " gentlest " + title, positions, triangles, tube_of[alternative])))
        children.append(add_node(label, children=[paths] + tubes,
                                 extras={"launched": one["launched"], "reached": len(one["streamlines"]),
                                         "kept": len(kept), "solvedSeconds": one["seconds"]}))
    corners = to_scene(pair[0]["target"])
    fan = np.array([(0, i, i + 1) for i in range(1, len(corners) - 1)], dtype=np.int64)
    children.append(add_node("Target", add_surface("Target " + key, corners, fan, target)))
    roots.append(add_node(titles[key], children=children))

gltf["scenes"][0]["nodes"] = [add_node("Ullrigg final routes" if arguments.final
                                       else "Ullrigg streamline routes" if arguments.routes
                                       else "Ullrigg streamline corridors" if arguments.corridors
                                       else "Ullrigg streamline bundles" if arguments.bundles
                                       else "Ullrigg streamlines" + (" with faults" if arguments.faults else ""),
                                       children=roots)]
# the filter goes into the file before it is written, so that the file says what it holds
if arguments.max_dls is not None:
    gltf["scenes"][0]["extras"] = {"maximumDls": arguments.max_dls, "unit": "deg/30 m",
                                   "stationLength": arguments.window}
if arguments.bundles and arguments.min_bundle_share is not None:
    gltf["scenes"][0].setdefault("extras", {})["minimumBundleSharePercent"] = arguments.min_bundle_share
if arguments.corridors and arguments.min_room is not None:
    gltf["scenes"][0].setdefault("extras", {})["minimumRoomM"] = arguments.min_room
if arguments.max_obliquity is not None:
    gltf["scenes"][0].setdefault("extras", {})["maximumFaultCrossingOffSquareDeg"] = arguments.max_obliquity
if arguments.final:
    gltf["scenes"][0].setdefault("extras", {})["routeShareLimitPercent"] = arguments.route_share

# ---- the GLB container --------------------------------------------------------------------------------
while len(blob) % 4:
    blob += b"\0"
gltf["buffers"] = [{"byteLength": len(blob)}]
text = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
text += b" " * ((4 - len(text) % 4) % 4)
suffix = "" if arguments.max_dls is None else "-dls" + format(arguments.max_dls, "g") + (
    "" if arguments.window == 30 else "-over" + str(arguments.window) + "m")
if arguments.bundles and arguments.min_bundle_share is not None:
    suffix += "-bundles" + format(arguments.min_bundle_share, "g") + "pct"
if arguments.corridors and arguments.min_room is not None:
    suffix += "-room" + format(arguments.min_room, "g") + "m"
if arguments.max_obliquity is not None:
    suffix += "-square" + format(arguments.max_obliquity, "g") + "deg"
if arguments.final and arguments.route_share != 25.0:
    suffix += "-routeshare" + format(arguments.route_share, "g") + "pct"
if arguments.routes and arguments.realizations:
    suffix += "-realizations"
if arguments.tubes:
    suffix += "-tubes"
out = os.path.join(folder, "ullrigg-streamlines" + suffix + ".glb")
with open(out, "wb") as f:
    f.write(struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(text) + 8 + len(blob)))
    f.write(struct.pack("<II", len(text), 0x4E4F534A) + text)
    f.write(struct.pack("<II", len(blob), 0x004E4942) + bytes(blob))
print("wrote", out, os.path.getsize(out) // 1024, "kB,", len(gltf["nodes"]), "nodes,",
      len(gltf["meshes"]), "meshes")
