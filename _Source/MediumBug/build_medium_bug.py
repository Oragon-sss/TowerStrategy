# Medium bug: rig + Walk / Attack animations, built procedurally from the Tripo mesh.
#
#   blender -b --python build_medium_bug.py -- [--debug <dir>] [--no-export]
#
# Input : source/medbug_mirrored.glb  (static mesh, head towards -X, symmetric left/right)
# Output: export/MediumBug.glb        (skinned, clips "Walk" and "Attack", same conventions as SmallBug/HeavyBug:
#                                      head towards glTF +Z, feet on y = 0, world-aligned bones "root/body/head/leg_*")
#         MediumBug.blend
#
# Working space below is Blender's: forward = -Y, up = +Z, "R" = +X.

import bpy, sys, os, math
from mathutils import Vector, Matrix, Quaternion

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "source", "medbug_mirrored.glb")
OUT_GLB = os.path.join(HERE, "export", "MediumBug.glb")
OUT_BLEND = os.path.join(HERE, "MediumBug.blend")

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
DEBUG_DIR = argv[argv.index("--debug") + 1] if "--debug" in argv else None
NO_EXPORT = "--no-export" in argv

FPS = 30

# ----------------------------------------------------------------------------------------------------------------
# Skeleton layout (R side; L is mirrored). Every bone is world-aligned at rest, so a bone's local rotation is a
# rotation about the armature axes in its parent's frame.
# ----------------------------------------------------------------------------------------------------------------

V = Vector

JOINTS = {
    "body": V((0.0, 0.03, 0.30)),
    "head": V((0.0, -0.19, 0.31)),
    "mandible_R": V((0.105, -0.268, 0.292)),
    "leg_FR_upper": V((0.135, -0.115, 0.28)),
    "leg_FR_lower": V((0.272, -0.207, 0.228)),
    "leg_MR": V((0.10, 0.03, 0.27)),
    "leg_BR_upper": V((0.12, 0.215, 0.25)),
    "leg_BR_lower": V((0.145, 0.238, 0.165)),
}
TIPS = {
    "head": V((0.0, -0.45, 0.37)),
    "mandible_R": V((0.0642, -0.3129, 0.2069)),
    "leg_FR_lower": V((0.296, -0.3244, 0.0)),
    "leg_MR": V((0.11, 0.04, 0.165)),
    "leg_BR_lower": V((0.3189, 0.3729, 0.0019)),
}
# Where the upper leg segment bends on its way from the hip to the knee (only used to find its geometry).
ELBOWS = {
    "leg_FR_upper": V((0.20, -0.135, 0.20)),
    "leg_BR_upper": V((0.135, 0.228, 0.20)),
}
MID_STUB_TIPS = [V((0.0929, 0.0396, 0.1609)), V((0.06, 0.05, 0.19))]     # two short vestigial legs per side share a bone


def mirror(v):
    return V((-v.x, v.y, v.z))


# ----------------------------------------------------------------------------------------------------------------
# Mesh import
# ----------------------------------------------------------------------------------------------------------------

def import_mesh():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=SRC)
    obj = [o for o in bpy.context.scene.objects if o.type == "MESH"][0]
    me = obj.data
    me.transform(obj.matrix_world)
    obj.matrix_world = Matrix.Identity(4)
    me.transform(Matrix.Rotation(math.radians(90), 4, "Z"))        # head: -X  ->  -Y
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    me.transform(Matrix.Translation((-(min(xs) + max(xs)) / 2, -(min(ys) + max(ys)) / 2, -min(zs))))
    me.update()
    obj.name = "MediumBug"
    me.name = "MediumBug"
    if me.materials:
        me.materials[0].name = "MediumBug"
    return obj


class Graph:
    """Welded view of the mesh: Tripo splits vertices along UV seams, connectivity needs them merged."""

    def __init__(self, me):
        key2id = {}
        self.pos = []
        self.of_vertex = []
        for v in me.vertices:
            k = (round(v.co.x, 5), round(v.co.y, 5), round(v.co.z, 5))
            if k not in key2id:
                key2id[k] = len(self.pos)
                self.pos.append(v.co.copy())
            self.of_vertex.append(key2id[k])
        self.adj = [set() for _ in self.pos]
        for e in me.edges:
            a, b = self.of_vertex[e.vertices[0]], self.of_vertex[e.vertices[1]]
            if a != b:
                self.adj[a].add(b)
                self.adj[b].add(a)

        self.index = {k: i for k, i in key2id.items()}

    def nearest(self, p):
        return min(range(len(self.pos)), key=lambda i: (self.pos[i] - p).length_squared)

    def nearest_cached(self, p):
        """Index of a welded vertex given its exact position."""
        return self.index[(round(p.x, 5), round(p.y, 5), round(p.z, 5))]


class Cut:
    """A joint: a disc across a limb. Geometry behind the disc belongs to the parent, in front of it to the child."""

    def __init__(self, point, normal, radius, blend):
        self.point = point
        self.normal = normal.normalized()
        self.radius = radius
        self.blend = blend

    def coords(self, p):
        rel = p - self.point
        d = rel.dot(self.normal)
        return d, (rel - d * self.normal).length

    def blocks(self, p):
        d, r = self.coords(p)
        return d < -self.blend / 2 and r < self.radius

    def weight(self, p):
        d, r = self.coords(p)
        if r >= self.radius:
            return 1.0
        t = min(1.0, max(0.0, d / self.blend + 0.5))
        return t * t * (3 - 2 * t)

    def mirrored(self):
        return Cut(mirror(self.point), mirror(self.normal), self.radius, self.blend)


def segment_distance(p, a, b):
    ab = b - a
    t = min(1.0, max(0.0, (p - a).dot(ab) / ab.length_squared))
    return (p - (a + ab * t)).length


def flood(graph, seed, cut, within=None, limit=None):
    """Vertices reachable from the seed without passing the cut (optionally staying inside `within` / `limit(p)`)."""
    start = graph.nearest(seed)
    region = {start}
    stack = [start]
    while stack:
        a = stack.pop()
        for b in graph.adj[a]:
            if b in region:
                continue
            if within is not None and b not in within:
                continue
            p = graph.pos[b]
            if cut.blocks(p) or (limit is not None and not limit(p)):
                continue
            region.add(b)
            stack.append(b)
    return region


def segment(graph):
    """Returns {bone: (welded vertices, cut)} for every bone except 'body' (which keeps the remainder)."""
    J, T = JOINTS, TIPS
    parts = {}

    def capsule(points, radius):
        def inside(p):
            return min(segment_distance(p, a, b) for a, b in zip(points, points[1:])) < radius
        return inside

    for suffix, f in (("R", lambda v: v), ("L", mirror)):
        fc = (lambda c: c) if suffix == "R" else (lambda c: c.mirrored())
        n = lambda base: base.replace("R", suffix)

        # Legs: the blade (lower) first, stopped by a disc across the thin upper segment; then the upper segment,
        # stopped by a disc at the hip and kept inside a thin capsule so it cannot creep onto the belly.
        for upper, lower, r_tube, r_knee in (("leg_FR_upper", "leg_FR_lower", 0.055, 0.05),
                                             ("leg_BR_upper", "leg_BR_lower", 0.05, 0.04)):
            hip, elbow, knee, tip = J[upper], ELBOWS[upper], J[lower], T[lower]
            into_knee = (knee - elbow).normalized()
            knee_cut = Cut(knee - into_knee * 0.015, into_knee, r_knee, 0.02)
            blade = flood(graph, f(tip), fc(knee_cut), limit=capsule([f(knee), f(tip)], 0.16))
            down = (elbow - hip).normalized()
            hip_cut = Cut(hip + down * 0.02, down, r_tube + 0.02, 0.03)
            tube = capsule([f(hip), f(elbow), f(knee)], r_tube)
            whole = flood(graph, f(tip), fc(hip_cut), limit=lambda p: tube(p) or graph.nearest_cached(p) in blade)
            parts[n(upper)] = (whole, fc(hip_cut))
            parts[n(lower)] = (blade, fc(knee_cut))

        stub_cut = fc(Cut(V((J["leg_MR"].x, J["leg_MR"].y, 0.238)), V((0, 0, -1)), 9.0, 0.02))
        stubs = set()
        for tip in MID_STUB_TIPS:
            stubs |= flood(graph, f(tip), stub_cut, limit=capsule([f(V((tip.x, tip.y, 0.27))), f(tip)], 0.04))
        parts[n("leg_MR")] = (stubs, stub_cut)

    neck = Cut(J["head"], V((0, -1, 0)), 9.0, 0.03)
    head = flood(graph, T["head"], neck)
    parts["head"] = (head, neck)
    for suffix, f in (("R", lambda v: v), ("L", mirror)):
        base, tip = J["mandible_R"], T["mandible_R"]
        axis = (tip - base).normalized()
        cut = Cut(base + axis * 0.012, axis, 9.0, 0.014)
        if suffix == "L":
            cut = cut.mirrored()
        parts["mandible_" + suffix] = (flood(graph, f(tip), cut, within=head, limit=capsule([f(base), f(tip)], 0.04)), cut)
    return parts


PARENT = {
    "body": "root", "head": "body",
    "mandible_R": "head", "mandible_L": "head",
    "leg_FR_upper": "body", "leg_FR_lower": "leg_FR_upper",
    "leg_FL_upper": "body", "leg_FL_lower": "leg_FL_upper",
    "leg_MR": "body", "leg_ML": "body",
    "leg_BR_upper": "body", "leg_BR_lower": "leg_BR_upper",
    "leg_BL_upper": "body", "leg_BL_lower": "leg_BL_upper",
}
BONE_ORDER = ["root", "body", "head", "mandible_R", "mandible_L",
              "leg_FR_upper", "leg_FR_lower", "leg_FL_upper", "leg_FL_lower",
              "leg_MR", "leg_ML",
              "leg_BR_upper", "leg_BR_lower", "leg_BL_upper", "leg_BL_lower"]


def weights_from_parts(graph, parts):
    """Each part hands its vertices over from its parent bone across the blend zone of its cut."""
    n = len(graph.pos)
    w = [{"body": 1.0} for _ in range(n)]
    order = [b for b in BONE_ORDER if b in parts]       # parents come first
    for bone in order:
        region, cut = parts[bone]
        parent = PARENT[bone]
        for i in region:
            t = cut.weight(graph.pos[i])
            have = w[i].get(parent, 0.0)
            if have <= 0.0:
                continue
            w[i][bone] = w[i].get(bone, 0.0) + have * t
            w[i][parent] = have * (1 - t)
    return w


def rest_position(name):
    if name == "root":
        return V((0, 0, 0))
    if name in JOINTS:
        return JOINTS[name].copy()
    return mirror(JOINTS[name.replace("L", "R")])


def tip_position(name):
    if name in TIPS:
        return TIPS[name].copy()
    return mirror(TIPS[name.replace("L", "R")])


def build_armature(obj, graph, weights):
    arm = bpy.data.armatures.new("BugRig")
    rig = bpy.data.objects.new("BugRig", arm)
    bpy.context.scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    for name in BONE_ORDER:
        b = arm.edit_bones.new(name)
        b.head = rest_position(name)
        b.tail = b.head + V((0, 0.06, 0))       # +Y with zero roll == identity rest orientation
        b.roll = 0.0
        if name in PARENT:
            b.parent = arm.edit_bones[PARENT[name]]
    bpy.ops.object.mode_set(mode="OBJECT")
    for name in BONE_ORDER:
        m = arm.bones[name].matrix_local.to_3x3()
        assert all(abs(m[i][j] - (i == j)) < 1e-5 for i in range(3) for j in range(3)), f"{name} is not world-aligned"

    groups = {name: obj.vertex_groups.new(name=name) for name in BONE_ORDER if name != "root"}
    for v in obj.data.vertices:
        for bone, value in weights[graph.of_vertex[v.index]].items():
            if value > 1e-4:
                groups[bone].add([v.index], value, "REPLACE")
    obj.parent = rig
    mod = obj.modifiers.new("Armature", "ARMATURE")
    mod.object = rig
    return rig


# ----------------------------------------------------------------------------------------------------------------
# Debug renders
# ----------------------------------------------------------------------------------------------------------------

PALETTE = {
    "body": (0.55, 0.55, 0.55), "head": (0.95, 0.85, 0.2),
    "mandible_R": (0.2, 0.9, 0.9), "mandible_L": (0.1, 0.6, 0.9),
    "leg_FR_upper": (0.9, 0.2, 0.2), "leg_FR_lower": (1.0, 0.6, 0.1),
    "leg_FL_upper": (0.9, 0.2, 0.2), "leg_FL_lower": (1.0, 0.6, 0.1),
    "leg_MR": (0.9, 0.3, 0.9), "leg_ML": (0.9, 0.3, 0.9),
    "leg_BR_upper": (0.2, 0.3, 0.95), "leg_BR_lower": (0.2, 0.85, 0.3),
    "leg_BL_upper": (0.2, 0.3, 0.95), "leg_BL_lower": (0.2, 0.85, 0.3),
}


class Shooter:
    def __init__(self, width=1400, height=1100):
        scene = bpy.context.scene
        self.scene = scene
        scene.render.engine = "BLENDER_WORKBENCH"
        scene.render.resolution_x, scene.render.resolution_y = width, height
        self.w = width
        sh = scene.display.shading
        sh.light = "STUDIO"
        sh.show_cavity = True
        sh.cavity_type = "BOTH"
        sh.show_object_outline = True
        self.shading = sh
        self.cam_data = bpy.data.cameras.new("cam")
        self.cam_data.type = "ORTHO"
        self.cam = bpy.data.objects.new("cam", self.cam_data)
        scene.collection.objects.link(self.cam)
        scene.camera = self.cam

    def shot(self, path, right, up, center, ppu=1000, clip_start=0.01, dist=5.0):
        right, up = V(right).normalized(), V(up).normalized()
        back = right.cross(up)
        m = Matrix((right, up, back)).transposed().to_4x4()
        m.translation = V(center) + back * dist
        self.cam.matrix_world = m
        self.cam_data.ortho_scale = self.w / ppu
        self.cam_data.clip_start = clip_start
        self.cam_data.clip_end = 20
        self.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)

    def standard(self, prefix, ppu=1000):
        c = (0, 0, 0.3)
        self.shot(prefix + "_sideL.png", (0, -1, 0), (0, 0, 1), c, ppu)       # px = 700 - y*ppu, py = 550 - (z-0.3)*ppu
        self.shot(prefix + "_bottom.png", (1, 0, 0), (0, -1, 0), (0, 0, 0), ppu)  # px = 700 + x*ppu, py = 550 + y*ppu
        self.shot(prefix + "_top.png", (-1, 0, 0), (0, -1, 0), (0, 0, 0), ppu)    # px = 700 - x*ppu, py = 550 + y*ppu
        self.shot(prefix + "_front.png", (1, 0, 0), (0, 0, 1), c, ppu)        # px = 700 + x*ppu
        self.shot(prefix + "_back.png", (-1, 0, 0), (0, 0, 1), c, ppu)        # px = 700 - x*ppu


def paint_weights(obj, graph, weights):
    me = obj.data
    attr = me.color_attributes.new("skin", "FLOAT_COLOR", "POINT")
    for v in me.vertices:
        col = V((0, 0, 0))
        for bone, value in weights[graph.of_vertex[v.index]].items():
            col += V(PALETTE[bone]) * value
        attr.data[v.index].color = (col.x, col.y, col.z, 1.0)
    me.color_attributes.active_color = attr
    me.color_attributes.render_color_index = me.color_attributes.find("skin")


def joint_markers():
    made = []
    for name in BONE_ORDER[1:]:
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.012, location=rest_position(name), segments=12, ring_count=6)
        o = bpy.context.object
        o.color = (0, 1, 0, 1)
        o.show_in_front = True
        made.append(o)
    for name in ("head", "mandible_R", "mandible_L", "leg_FR_lower", "leg_FL_lower", "leg_MR", "leg_ML", "leg_BR_lower", "leg_BL_lower"):
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.009, location=tip_position(name), segments=12, ring_count=6)
        o = bpy.context.object
        o.color = (1, 0, 1, 1)
        o.show_in_front = True
        made.append(o)
    return made


def report(graph, parts):
    for name in BONE_ORDER:
        if name not in parts:
            continue
        region, cut = parts[name]
        ps = [graph.pos[i] for i in region]
        lo = [round(min(p[k] for p in ps), 3) for k in range(3)]
        hi = [round(max(p[k] for p in ps), 3) for k in range(3)]
        ring = [p for p in ps if abs(cut.coords(p)[0]) < cut.blend and cut.coords(p)[1] < cut.radius]
        centre = sum(ring, V((0, 0, 0))) / len(ring) if ring else None
        rmax = max((cut.coords(p)[1] for p in ring), default=0)
        low = min(ps, key=lambda p: p.z)
        print(f"     lowest {[round(c, 4) for c in low]}")
        print(f"PART {name:14s} n={len(region):5d} lo={lo} hi={hi} ring={len(ring)} centre={None if centre is None else [round(c, 3) for c in centre]} rmax={rmax:.3f}")


# ----------------------------------------------------------------------------------------------------------------
# Animation. Poses are described in armature space (body transform, foot targets, a few direct rotations) and
# turned into local bone rotations; legs are solved with two-bone IK so planted feet stay planted.
# ----------------------------------------------------------------------------------------------------------------

X, Y, Z = V((1, 0, 0)), V((0, 1, 0)), V((0, 0, 1))
LEGS = {"FR": ("leg_FR_upper", "leg_FR_lower"), "FL": ("leg_FL_upper", "leg_FL_lower"),
        "BR": ("leg_BR_upper", "leg_BR_lower"), "BL": ("leg_BL_upper", "leg_BL_lower")}


def rot(axis, degrees):
    return Quaternion(axis, math.radians(degrees))


def pitch_up(degrees):          # head rises
    return rot(X, -degrees)


def smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3 - 2 * t)


EASE = {
    "linear": lambda t: t,
    "smooth": smooth,
    "in": lambda t: t * t,                      # accelerating: wind-up released
    "out": lambda t: 1 - (1 - t) * (1 - t),     # decelerating: settling
}


def track(p, keys):
    """keys: [(time, value, ease used to arrive at this key)], times ascending; value: float, Vector or Quaternion."""
    if p <= keys[0][0]:
        return keys[0][1]
    for (t0, v0, _), (t1, v1, ease) in zip(keys, keys[1:]):
        if p <= t1:
            k = EASE[ease]((p - t0) / (t1 - t0))
            if isinstance(v0, Quaternion):
                return v0.slerp(v1, k)
            return v0 + (v1 - v0) * k
    return keys[-1][1]


def basis(v, n):
    x = v.normalized()
    z = n.normalized()
    y = z.cross(x)
    return Matrix((x, y, z)).transposed()


class Pose:
    def __init__(self):
        self.body_rot = Quaternion()
        self.body_pivot = rest_position("body")       # the body rotates about this point (armature space)
        self.body_shift = V((0, 0, 0))
        self.head = Quaternion()                      # local to the body
        self.jaw = 0.0                                # mandibles opening, degrees
        self.stub = {"R": Quaternion(), "L": Quaternion()}
        self.feet = {leg: tip_position(bones[1]) for leg, bones in LEGS.items()}
        self.reach_error = 0.0

    def solve(self):
        """-> {bone: (location or None, local rotation)}"""
        body0 = rest_position("body")
        rb = self.body_rot.to_matrix()
        pb = self.body_pivot + rb @ (body0 - self.body_pivot) + self.body_shift
        out = {"body": (pb - body0, self.body_rot.copy()), "head": (None, self.head.copy())}
        out["mandible_R"] = (None, rot(Y, -self.jaw))
        out["mandible_L"] = (None, rot(Y, self.jaw))
        out["leg_MR"] = (None, self.stub["R"].copy())
        out["leg_ML"] = (None, self.stub["L"].copy())
        self.reach_error = 0.0
        for leg, (upper, lower) in LEGS.items():
            h0, k0, t0 = rest_position(upper), rest_position(lower), tip_position(lower)
            hip = pb + rb @ (h0 - body0)
            a0, b0 = k0 - h0, t0 - k0
            l1, l2 = a0.length, b0.length
            c = self.feet[leg] - hip
            d = min(max(c.length, abs(l1 - l2) + 1e-4), l1 + l2 - 1e-4)
            self.reach_error = max(self.reach_error, abs(c.length - d))
            u = c.normalized()
            u0 = (t0 - h0).normalized()
            pole0 = (a0 - a0.dot(u0) * u0).normalized()
            # The knee keeps its rest side: carry the rest pole with the body, then with the swing of the leg.
            swing = (rb @ u0).rotation_difference(u)
            pole = swing @ (rb @ pole0)
            pole = (pole - pole.dot(u) * u).normalized()
            cos_a = (l1 * l1 + d * d - l2 * l2) / (2 * l1 * d)
            sin_a = math.sqrt(max(0.0, 1 - cos_a * cos_a))
            knee = hip + u * (l1 * cos_a) + pole * (l1 * sin_a)
            tip = hip + u * d
            n0 = a0.cross(b0)
            n = (knee - hip).cross(tip - knee)
            r1 = basis(knee - hip, n) @ basis(a0, n0).inverted()
            r2 = basis(tip - knee, n) @ basis(b0, n0).inverted()
            out[upper] = (None, (rb.inverted() @ r1).to_quaternion())
            out[lower] = (None, (r1.inverted() @ r2).to_quaternion())
        return out


# ---- Walk: a trot. Diagonal pairs (FR+BL, FL+BR) step together; the body bobs and sways over planted feet. ------

WALK_FRAMES = 24            # 0.8 s; frame 24 == frame 0
STRIDE = 0.18               # ground covered by a planted foot (model units, the model is ~0.9 long)
WALK_PHASE = {"FR": 0.0, "BL": 0.04, "FL": 0.5, "BR": 0.54}
WALK_HOME = {"F": V((0.0, 0.045, 0.0)), "B": V((-0.025, -0.055, 0.0))}     # where a foot rests mid-stance, vs rest
WALK_LIFT = {"F": 0.085, "B": 0.065}


def walk_foot(leg, p):
    side = -1.0 if leg[1] == "L" else 1.0
    home = tip_position(LEGS[leg][1]) + V((WALK_HOME[leg[0]].x * side, WALK_HOME[leg[0]].y, 0.0))
    s = (p + WALK_PHASE[leg]) % 1.0
    duty = 0.5
    if s < duty:                                    # planted: slides back under the body at constant speed
        k = s / duty
        return home + V((0, -STRIDE / 2 + STRIDE * k, 0))
    k = (s - duty) / (1 - duty)                     # in the air: swings forward
    lift = math.sin(math.pi * k) ** 0.8 * WALK_LIFT[leg[0]]
    forward = STRIDE / 2 - STRIDE * (0.5 - 0.5 * math.cos(math.pi * k))
    return home + V((side * 0.02 * math.sin(math.pi * k), forward, lift))


def walk_pose(p):
    w = 2 * math.pi * p
    pose = Pose()
    pose.body_shift = V((0.006 * math.sin(w), 0.0, -0.018 + 0.007 * math.cos(2 * w + 0.6)))
    pose.body_rot = rot(Z, 2.6 * math.sin(w + 0.4)) @ rot(Y, 2.4 * math.sin(w)) @ pitch_up(1.0 + 1.2 * math.sin(2 * w))
    pose.head = rot(Z, -3.0 * math.sin(w + 0.9)) @ pitch_up(-1.5 + 2.5 * math.sin(2 * w + 1.4))
    pose.jaw = 5.0 + 5.0 * math.sin(2 * w + 2.0)
    pose.stub["R"] = rot(X, 16 * math.sin(w + 1.0))
    pose.stub["L"] = rot(X, 16 * math.sin(w + 1.0 + math.pi))
    for leg in LEGS:
        pose.feet[leg] = walk_foot(leg, p)
    return pose


# ---- Attack: rears up on the hind legs, raises both scythes, slams them down ahead with a horn thrust. ----------

ATTACK_FRAMES = 30          # 1.0 s; starts and ends in the rest stance so it can loop while the bug keeps hitting


def attack_pose(p):
    pose = Pose()
    pose.body_pivot = V((0.0, 0.24, 0.12))                     # between the hind feet: the bug rocks back on them
    rear = track(p, [(0.0, 0.0, "smooth"), (0.30, 17.0, "smooth"), (0.36, 15.0, "linear"), (0.46, -6.0, "in"),
                     (0.56, -4.0, "out"), (1.0, 0.0, "smooth")])
    lunge = track(p, [(0.0, 0.0, "smooth"), (0.30, 0.035, "smooth"), (0.36, 0.03, "linear"), (0.46, -0.075, "in"),
                      (0.58, -0.06, "out"), (1.0, 0.0, "smooth")])
    drop = track(p, [(0.0, 0.0, "smooth"), (0.30, 0.01, "smooth"), (0.46, -0.02, "in"), (0.58, -0.014, "out"),
                     (1.0, 0.0, "smooth")])
    pose.body_rot = pitch_up(rear)
    pose.body_shift = V((0.0, lunge, drop))
    pose.head = pitch_up(track(p, [(0.0, 0.0, "smooth"), (0.28, 16.0, "smooth"), (0.36, 14.0, "linear"),
                                   (0.47, -17.0, "in"), (0.60, -8.0, "out"), (1.0, 0.0, "smooth")]))
    pose.jaw = track(p, [(0.0, 0.0, "smooth"), (0.30, 26.0, "smooth"), (0.38, 26.0, "linear"), (0.47, -6.0, "in"),
                         (0.62, 4.0, "out"), (1.0, 0.0, "smooth")])
    flare = track(p, [(0.0, 0.0, "smooth"), (0.30, -22.0, "smooth"), (0.46, 20.0, "in"), (1.0, 0.0, "smooth")])
    pose.stub["R"] = rot(X, flare)
    pose.stub["L"] = rot(X, flare)

    for leg, delay in (("FR", 0.0), ("FL", 0.03)):             # the left scythe lands a beat later
        side = -1.0 if leg[1] == "L" else 1.0
        rest = tip_position("leg_FR_lower")
        q = p - delay if 0.1 < p < 0.9 else p
        path = [
            (0.00, rest, "smooth"),
            (0.14, V((0.34, -0.27, 0.16)), "in"),
            (0.32, V((0.33, -0.20, 0.56)), "out"),             # raised high and wide
            (0.38, V((0.32, -0.21, 0.57)), "linear"),
            (0.47, V((0.16, -0.56, 0.04)), "in"),              # slam: forward, inward, into the target
            (0.56, V((0.17, -0.55, 0.025)), "out"),
            (0.76, V((0.27, -0.43, 0.11)), "smooth"),
            (1.00, rest, "smooth"),
        ]
        target = track(q, path)
        pose.feet[leg] = V((target.x * side, target.y, target.z))
    return pose


CLIPS = [("Walk", WALK_FRAMES, walk_pose), ("Attack", ATTACK_FRAMES, attack_pose)]


def apply_pose(rig, solved):
    for name, (loc, quat) in solved.items():
        pb = rig.pose.bones[name]
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = quat
        pb.location = loc if loc is not None else V((0, 0, 0))


def bake_clips(rig):
    scene = bpy.context.scene
    scene.render.fps = FPS
    rig.animation_data_create()
    for name, frames, pose_at in CLIPS:
        action = bpy.data.actions.new(name)
        rig.animation_data.action = action
        last = {}
        worst = 0.0
        for f in range(frames + 1):
            pose = pose_at((f % frames) / frames)       # last frame repeats the first: seamless loop
            solved = pose.solve()
            worst = max(worst, pose.reach_error)
            for bone, (loc, quat) in solved.items():
                if bone in last and last[bone].dot(quat) < 0:
                    quat.negate()
                last[bone] = quat.copy()
            apply_pose(rig, solved)
            for bone, (loc, quat) in solved.items():
                pb = rig.pose.bones[bone]
                pb.keyframe_insert("rotation_quaternion", frame=f)
                if loc is not None:
                    pb.keyframe_insert("location", frame=f)
        print(f"CLIP {name}: {frames} frames, {frames / FPS:.2f} s, worst unreachable foot target {worst:.4f}")
        slot = rig.animation_data.action_slot
        rig.animation_data.action = None
        nla = rig.animation_data.nla_tracks.new()
        nla.name = name
        strip = nla.strips.new(name, 0, action)
        strip.name = name
        if slot is not None:
            strip.action_slot = slot
        nla.mute = True
    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = Quaternion()
        pb.location = V((0, 0, 0))


def export(obj, rig):
    os.makedirs(os.path.dirname(OUT_GLB), exist_ok=True)
    for track_ in rig.animation_data.nla_tracks:
        track_.mute = False
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.gltf(
        filepath=OUT_GLB, export_format="GLB", use_selection=True, export_yup=True,
        export_animations=True, export_animation_mode="NLA_TRACKS", export_force_sampling=True,
        export_optimize_animation_size=False, export_anim_slide_to_zero=True,
        export_skins=True, export_def_bones=False, export_armature_object_remove=True,
        export_image_format="AUTO", export_jpeg_quality=95, export_materials="EXPORT",
        export_cameras=False, export_lights=False, export_extras=False)
    for track_ in rig.animation_data.nla_tracks:
        track_.mute = True
    print("EXPORTED", OUT_GLB, os.path.getsize(OUT_GLB))


# ---- Preview sheets -------------------------------------------------------------------------------------------

def render_sheets(rig, out_dir):
    import numpy as np
    os.makedirs(out_dir, exist_ok=True)
    shooter = Shooter(560, 440)
    shooter.shading.color_type = "TEXTURE"
    right34 = V((1, -0.8, 0)).normalized()
    back34 = (V((-0.8, -1, 0)).normalized() * 0.85 + Z * 0.5).normalized()
    views = {
        "side": (V((0, -1, 0)), V((0, 0, 1)), (0, -0.05, 0.3)),
        "front34": (right34, back34.cross(right34), (0, -0.05, 0.28)),
        "top": (V((-1, 0, 0)), V((0, -1, 0)), (0, -0.05, 0.0)),
    }
    for name, frames, pose_at in CLIPS:
        picks = [round(i * frames / 12) for i in range(12)]
        for view, (right, up, centre) in views.items():
            tiles = []
            for f in picks:
                apply_pose(rig, pose_at(f / frames).solve())
                bpy.context.view_layer.update()
                path = os.path.join(out_dir, f"_tmp_{name}_{view}_{f:02d}.png")
                shooter.shot(path, right, up, centre, ppu=430)
                img = bpy.data.images.load(path)
                w, h = img.size
                px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
                tiles.append(px)
                bpy.data.images.remove(img)
                os.remove(path)
            cols = 4
            rows = (len(tiles) + cols - 1) // cols
            h, w = tiles[0].shape[:2]
            sheet = np.zeros((rows * h, cols * w, 4), dtype=np.float32)
            sheet[..., 3] = 1
            for i, tile in enumerate(tiles):
                r, c = divmod(i, cols)
                sheet[(rows - 1 - r) * h:(rows - r) * h, c * w:(c + 1) * w] = tile
            out = bpy.data.images.new("sheet", cols * w, rows * h, alpha=True)
            out.pixels = sheet.ravel()
            out.filepath_raw = os.path.join(out_dir, f"{name}_{view}.png")
            out.file_format = "PNG"
            out.save()
            bpy.data.images.remove(out)
    big = Shooter(1400, 1100)
    big.shading.color_type = "TEXTURE"
    for label, pose in (("attack_raised", attack_pose(0.34)), ("attack_impact", attack_pose(0.48)),
                        ("walk_a", walk_pose(0.2)), ("walk_b", walk_pose(0.7))):
        apply_pose(rig, pose.solve())
        bpy.context.view_layer.update()
        big.shot(os.path.join(out_dir, f"big_{label}_34.png"), right34, back34.cross(right34), (0, -0.1, 0.3), ppu=1100)
        big.shot(os.path.join(out_dir, f"big_{label}_side.png"), V((0, -1, 0)), V((0, 0, 1)), (0, -0.1, 0.3), ppu=1100)
    apply_pose(rig, Pose().solve())


# ----------------------------------------------------------------------------------------------------------------

def main():
    obj = import_mesh()
    graph = Graph(obj.data)
    parts = segment(graph)
    report(graph, parts)
    weights = weights_from_parts(graph, parts)

    if DEBUG_DIR:
        os.makedirs(DEBUG_DIR, exist_ok=True)
        paint_weights(obj, graph, weights)
        shooter = Shooter()
        shooter.shading.color_type = "VERTEX"
        shooter.standard(os.path.join(DEBUG_DIR, "skin"))
        markers = joint_markers()
        shooter.shading.color_type = "OBJECT"
        shooter.shading.show_xray = True
        shooter.shading.xray_alpha = 0.35
        shooter.standard(os.path.join(DEBUG_DIR, "joints"))
        shooter.shading.show_xray = False
        for o in markers:
            bpy.data.objects.remove(o)

    rig = build_armature(obj, graph, weights)
    bake_clips(rig)
    if DEBUG_DIR:
        obj.data.color_attributes.remove(obj.data.color_attributes["skin"])
        render_sheets(rig, os.path.join(DEBUG_DIR, "sheets"))
    if not NO_EXPORT:
        export(obj, rig)
        bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    return obj, rig


if __name__ == "__main__":
    main()
