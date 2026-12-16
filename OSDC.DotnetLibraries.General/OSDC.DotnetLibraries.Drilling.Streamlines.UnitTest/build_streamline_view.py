"""Builds the data for the streamline views from the scenes UllriggFactoryScene writes.

    dotnet test -c Release --filter "FullyQualifiedName~WriteStreamlineScenes"
    python build_streamline_view.py                  # wells only -> streamline-view/

    dotnet test -c Release --filter "FullyQualifiedName~WriteFaultedStreamlineScenes"
    python build_streamline_view.py --faults         # wells and faults -> streamline-faults-view/
    python build_streamline_view.py --bundles        # the same scene coloured by bundle -> streamline-bundles-view/

    dotnet test -c Release --filter "FullyQualifiedName~WriteCorridorScenes"
    python build_streamline_view.py --corridors      # the bundles turned into corridors -> streamline-corridors-view/

    dotnet test -c Release --filter "FullyQualifiedName~WriteRouteScenes"
    python build_streamline_view.py --routes         # corridors grouped into routes, no fault post-processing
                                                     # -> streamline-routes-view/

    dotnet test -c Release --filter "FullyQualifiedName~WriteFinalRouteScenes"
    python build_streamline_view.py --final          # the routes with the fault post-processing
                                                     # -> streamline-final-view/

    python -m http.server 8080 --bind 127.0.0.1     # then open <folder>/index.html

streamline-view/index.html is the one page; it shows its fault controls only when the data has faults.
The faulted folder gets a copy of it with its own title and introduction. Each path's points are
flattened into one array to keep the data small.
"""

import argparse, io, json, os, tempfile

options = argparse.ArgumentParser(description=__doc__.splitlines()[0])
options.add_argument("--faults", action="store_true",
                     help="build the view of the scene solved with the faults as well")
options.add_argument("--bundles", action="store_true",
                     help="build the bundle view of the faulted scene: the same paths, coloured by bundle")
options.add_argument("--corridors", action="store_true",
                     help="build the corridor view: the bundles of the faulted scene turned into factories")
options.add_argument("--routes", action="store_true",
                     help="build the route view: the corridors grouped into routes, without the fault post-processing")
options.add_argument("--final", action="store_true",
                     help="build the final view: the routes with the fault post-processing")
arguments = options.parse_args()
if arguments.final:
    arguments.routes = True
if arguments.routes:
    arguments.corridors = True
if arguments.corridors:
    arguments.bundles = True
if arguments.bundles:
    arguments.faults = True

here = os.path.dirname(os.path.abspath(__file__))
name = ("ullrigg-final-scene.json" if arguments.final
        else "ullrigg-route-scene.json" if arguments.routes
        else "ullrigg-corridor-scene.json" if arguments.corridors
        else "ullrigg-faulted-streamline-scene.json" if arguments.faults else "ullrigg-streamline-scene.json")
beside = os.path.join(here, name)
source = beside if os.path.exists(beside) else os.path.join(tempfile.gettempdir(), name)
scene = json.load(io.open(source, encoding="utf-8"))


def r1(x):
    return round(x, 1)


for one in scene["cases"]:
    for s in one["streamlines"]:
        s["p"] = [r1(x) for point in s["p"] for x in point]
for well in scene["wells"]:
    well["rings"] = [[[r1(x) for x in p] for p in ring] for ring in well["rings"]]
for one in scene["cases"]:
    for c in one.get("corridors", []):
        c["median"] = [[r1(x) for x in p] for p in c["median"]]
        c["rings"] = [[[r1(x) for x in p] for p in ring] for ring in c["rings"]]
        c["draws"] = [[[r1(x) for x in p] for p in d] for d in c["draws"]]
for fault in scene.get("faults", []):
    fault["pillars"] = [[[r1(x) for x in p] for p in stick] for stick in fault["pillars"]]

folder = os.path.join(here, "streamline-final-view" if arguments.final
                      else "streamline-routes-view" if arguments.routes
                      else "streamline-corridors-view" if arguments.corridors
                      else "streamline-bundles-view" if arguments.bundles
                      else "streamline-faults-view" if arguments.faults else "streamline-view")
os.makedirs(folder, exist_ok=True)
out = os.path.join(folder, "ullrigg-streamlines.json")
with io.open(out, "w", encoding="utf-8") as f:
    json.dump(scene, f, separators=(",", ":"))
print("wrote", out, os.path.getsize(out) // 1024, "kB")

if arguments.faults:
    page = io.open(os.path.join(here, "streamline-view", "index.html"), encoding="utf-8").read()
    start = page.index('<p id="intro">')
    end = page.index("</p>", start) + len("</p>")
    intro = ('<p id="intro">Candidate well paths traced by the flow solver, avoiding the 99 % position-'
             "uncertainty volumes of the 13 existing wells and steered by the faults: within "
             + format(scene.get("faultBandWidth", 50), "g") + " m of a fault, flow along it is made "
             + format(scene.get("faultContrast", 20), "g") + " times harder than flow across it, so paths "
             "cross faults squarely rather than run along them. Each target is reached from a new slot or "
             "as a sidetrack from U3 at 275 m MD.</p>")
    page = page[:start] + intro + page[end:]
    if arguments.final:
        final_intro = ('<p id="intro">The routes with the fault post-processing: every corridor is pulled back from '
                       "the faults it only grazes, and a route gives up the corridors that cross a fault the rest of "
                       "it passes by, within a budget of its paths. Paths avoid the 99 % uncertainty volumes of the "
                       "13 existing wells and are steered by the faults. What is left, with the realizations each "
                       "route hands out, is the end of the chain. Colours follow the route.</p>")
        page = page[:start] + final_intro + page[start + len(intro):]
        page = page.replace("<title>Ullrigg Streamlines</title>", "<title>Ullrigg Final Routes</title>", 1)
        page = page.replace("<h1>Ullrigg streamlines</h1>", "<h1>Ullrigg final routes</h1>", 1)
        page = page.replace('var DEFAULT_COLOUR = "alt";', 'var DEFAULT_COLOUR = "route";', 1)
        page = page.replace("var DEFAULT_STREAMLINES = true;", "var DEFAULT_STREAMLINES = false;", 1)
        page = page.replace("var DEFAULT_LAYERS = null;",
                            "var DEFAULT_LAYERS = { corridors: true, medians: false, draws: true, streamlines: false };", 1)
        page = page.replace("var DEFAULT_ROUTE_SHARE = null;", "var DEFAULT_ROUTE_SHARE = 25;", 1)
    elif arguments.routes:
        routes_intro = ('<p id="intro">The corridors grouped into routes: the corridors no uncertainty volume '
                        "separates form one route, and a route is what realizations are drawn from. Paths avoid "
                        "the 99 % uncertainty volumes of the 13 existing wells and are steered by the faults, but "
                        "the fault post-processing is not applied: no corridor is pulled back from a fault it "
                        "grazes, and none is given up to avoid one. Colours follow the route.</p>")
        page = page[:start] + routes_intro + page[start + len(intro):]
        page = page.replace("<title>Ullrigg Streamlines</title>", "<title>Ullrigg Streamline Routes</title>", 1)
        page = page.replace("<h1>Ullrigg streamlines</h1>", "<h1>Ullrigg streamline routes</h1>", 1)
        page = page.replace('var DEFAULT_COLOUR = "alt";', 'var DEFAULT_COLOUR = "route";', 1)
        page = page.replace("var DEFAULT_STREAMLINES = true;", "var DEFAULT_STREAMLINES = false;", 1)
        page = page.replace("var DEFAULT_LAYERS = null;",
                            "var DEFAULT_LAYERS = { corridors: true, medians: false, draws: true, streamlines: false };", 1)
    elif arguments.corridors:
        corridors_intro = ('<p id="intro">The bundles of the faulted scene turned into corridors: each is a median '
                           "path, a convex cross-section along it that keeps clear of the 99 % uncertainty volumes "
                           "of the 13 existing wells and of the other corridors, and a density new paths are drawn "
                           "from. Corridors that only graze a fault are pulled back from it. Colours follow the "
                           "bundle a corridor came from.</p>")
        page = page[:start] + corridors_intro + page[start + len(intro):]
        page = page.replace("<title>Ullrigg Streamlines</title>", "<title>Ullrigg Streamline Corridors</title>", 1)
        page = page.replace("<h1>Ullrigg streamlines</h1>", "<h1>Ullrigg streamline corridors</h1>", 1)
        page = page.replace('var DEFAULT_COLOUR = "alt";', 'var DEFAULT_COLOUR = "bundle";', 1)
        page = page.replace("var DEFAULT_STREAMLINES = true;", "var DEFAULT_STREAMLINES = false;", 1)
    elif arguments.bundles:
        bundles_intro = ('<p id="intro">The streamlines of the faulted scene, grouped into bundles: two paths share '
                         "a bundle when they travel together, in the same local group, at every cross-section "
                         "both reach. Each bundle is an alternative way to the target; its colour follows the "
                         "bundle. Paths avoid the 99 % uncertainty volumes of the 13 existing wells and are "
                         "steered to cross faults squarely.</p>")
        page = page[:start] + bundles_intro + page[start + len(intro):]
        page = page.replace("<title>Ullrigg Streamlines</title>", "<title>Ullrigg Streamline Bundles</title>", 1)
        page = page.replace("<h1>Ullrigg streamlines</h1>", "<h1>Ullrigg streamline bundles</h1>", 1)
        page = page.replace('var DEFAULT_COLOUR = "alt";', 'var DEFAULT_COLOUR = "bundle";', 1)
    else:
        page = page.replace("<title>Ullrigg Streamlines</title>", "<title>Ullrigg Streamlines with Faults</title>", 1)
        page = page.replace("<h1>Ullrigg streamlines</h1>", "<h1>Ullrigg streamlines with faults</h1>", 1)
    target = os.path.join(folder, "index.html")
    io.open(target, "w", encoding="utf-8").write(page)
    print("wrote", target)
