# Flying bug: rig + flight / dive / latch / attack animations, built procedurally from the Tripo mesh.
#
#   blender -b --python build_fly_bug.py -- [--debug <dir>] [--no-export]
#
# Input : source/flybug_mirrored.glb  (static mesh in its flight pose: wings spread, legs hanging, head towards -Y)
# Output: export/FlyBug.glb           (skinned; clips Fly, DiveAttack, DiveLatch, AttackGround, AttackWall,
#                                      TakeOffGround, TakeOffWall)
#         FlyBug.blend
#
# Conventions (same as the other bugs): head towards glTF +Z, world-aligned bones, no root motion.
# Working space below is Blender's: forward = -Y, up = +Z, "R" = +X.
#
# How the clips expect the game to place the root:
#   Fly, DiveAttack     root upright on the flight path, turned only around the vertical axis. The nose-down
#                       tilt of the dive is inside the clip.
#   AttackGround/Wall   the root's ground plane is the surface the bug sits on (for a wall: root up = wall normal,
#                       root forward = up the wall).
#   DiveLatch           starts in the DiveAttack pose and ends in the perched pose. While it plays the game moves
#                       the root onto the surface and turns it from "upright" to "surface" orientation.
#   TakeOffGround/Wall  start in the perched / clinging pose and end in Fly's first frame. The root stays on the
#                       surface for the first 9 frames (the push-off), then the game carries it away and turns it
#                       upright, facing the surface it left.

import bpy, sys, os, math
from mathutils import Vector, Matrix, Quaternion

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "source", "flybug_mirrored.glb")
OUT_GLB = os.path.join(HERE, "export", "FlyBug.glb")
OUT_BLEND = os.path.join(HERE, "FlyBug.blend")

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
DEBUG_DIR = argv[argv.index("--debug") + 1] if "--debug" in argv else None
NO_EXPORT = "--no-export" in argv

FPS = 30
V = Vector
X, Y, Z = V((1, 0, 0)), V((0, 1, 0)), V((0, 0, 1))

# ----------------------------------------------------------------------------------------------------------------
# Skeleton layout (R side and centre line; L is mirrored). Positions were read off the limbs' centre-lines.
# Every bone is world-aligned at rest, so a bone's local rotation is a rotation about the armature axes in its
# parent's frame.
# ----------------------------------------------------------------------------------------------------------------

JOINTS = {
    "body": V((0.0, -0.06, 0.22)),
    "head": V((0.0, -0.185, 0.21)),
    "mandible_R": V((0.027, -0.236, 0.122)),
    "abdomen": V((0.0, 0.03, 0.215)),
    "elytron_R": V((0.05, -0.11, 0.285)),
    "wing_R": V((0.088, -0.075, 0.242)),
    "leg_FR_upper": V((0.045, -0.127, 0.177)),
    "leg_FR_lower": V((0.086, -0.135, 0.131)),
    "leg_FR_claw": V((0.105, -0.160, 0.074)),
    "leg_MR_upper": V((0.052, -0.043, 0.175)),
    "leg_MR_lower": V((0.135, -0.040, 0.118)),
    "leg_MR_claw": V((0.160, -0.028, 0.050)),
    "leg_BR_upper": V((0.052, 0.080, 0.186)),
    "leg_BR_lower": V((0.135, 0.180, 0.172)),
    "leg_BR_claw": V((0.176, 0.236, 0.112)),
}
TIPS = {
    "head": V((0.0, -0.263, 0.163)),
    "mandible_R": V((0.0202, -0.2455, 0.0674)),
    "abdomen": V((0.0, 0.235, 0.225)),
    "elytron_R": V((0.2147, -0.1107, 0.4063)),
    "wing_R": V((0.492, -0.1146, 0.3485)),
    "leg_FR_claw": V((0.1319, -0.1261, 0.0289)),
    "leg_MR_claw": V((0.1473, -0.0067, 0.0)),
    "leg_BR_claw": V((0.1743, 0.2629, 0.0616)),
}
# Bends of the upper segment on its way from the hip to the knee (only used to find its geometry).
VIA = {
    "leg_MR_upper": [V((0.104, -0.051, 0.160))],
    "leg_BR_upper": [V((0.098, 0.137, 0.171)), V((0.117, 0.150, 0.190))],
}

PARENT = {"body": "root", "head": "body", "mandible_R": "head", "mandible_L": "head", "abdomen": "body",
          "elytron_R": "body", "elytron_L": "body", "wing_R": "body", "wing_L": "body"}
BONE_ORDER = ["root", "body", "head", "mandible_R", "mandible_L", "abdomen",
              "elytron_R", "elytron_L", "wing_R", "wing_L"]
LEGS = {}
for _row, _parent in (("F", "body"), ("M", "body"), ("B", "abdomen")):
    for _side in "RL":
        _leg = _row + _side
        _bones = tuple(f"leg_{_leg}_{part}" for part in ("upper", "lower", "claw"))
        LEGS[_leg] = _bones
        PARENT[_bones[0]] = _parent
        PARENT[_bones[1]] = _bones[0]
        PARENT[_bones[2]] = _bones[1]
        BONE_ORDER.extend(_bones)


def mirror(v):
    return V((-v.x, v.y, v.z))


def _lookup(table, name):
    if name in table:
        return table[name]
    twin = name.replace("_L", "_R") if name.endswith("_L") else name.replace("L_", "R_")
    value = table[twin]
    return [mirror(p) for p in value] if isinstance(value, list) else mirror(value)


def rest_position(name):
    return V((0, 0, 0)) if name == "root" else _lookup(JOINTS, name).copy()


def tip_position(name):
    return _lookup(TIPS, name).copy()


# ----------------------------------------------------------------------------------------------------------------
# Mesh import and segmentation
# ----------------------------------------------------------------------------------------------------------------

def import_mesh():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=SRC)
    obj = [o for o in bpy.context.scene.objects if o.type == "MESH"][0]
    me = obj.data
    me.transform(obj.matrix_world)
    obj.matrix_world = Matrix.Identity(4)
    me.update()
    obj.name = "FlyBug"
    me.name = "FlyBug"
    if me.materials:
        me.materials[0].name = "FlyBug"
    return obj


class Graph:
    """Welded view of the mesh: Tripo splits vertices along UV seams, connectivity needs them merged."""

    def __init__(self, me):
        self.index = {}
        self.pos = []
        self.of_vertex = []
        for v in me.vertices:
            k = self.key(v.co)
            if k not in self.index:
                self.index[k] = len(self.pos)
                self.pos.append(v.co.copy())
            self.of_vertex.append(self.index[k])
        self.adj = [set() for _ in self.pos]
        for e in me.edges:
            a, b = self.of_vertex[e.vertices[0]], self.of_vertex[e.vertices[1]]
            if a != b:
                self.adj[a].add(b)
                self.adj[b].add(a)

    @staticmethod
    def key(p):
        return (round(p.x, 5), round(p.y, 5), round(p.z, 5))

    def nearest(self, p):
        return min(range(len(self.pos)), key=lambda i: (self.pos[i] - p).length_squared)

    def at(self, p):
        return self.index[self.key(p)]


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


def capsule(points, radius):
    def inside(p):
        return min(segment_distance(p, a, b) for a, b in zip(points, points[1:])) < radius
    return inside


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
    parts = {}

    neck = Cut(rest_position("head"), V((0, -1, 0)), 9.0, 0.02)
    head = flood(graph, tip_position("head"), neck, limit=lambda p: abs(p.x) < 0.11)
    parts["head"] = (head, neck)

    waist = Cut(rest_position("abdomen"), V((0, 1, 0)), 9.0, 0.03)
    parts["abdomen"] = (flood(graph, tip_position("abdomen"), waist), waist)

    for side in "RL":
        f = (lambda v: v) if side == "R" else mirror
        fc = (lambda c: c) if side == "R" else (lambda c: c.mirrored())

        base, tip = JOINTS["mandible_R"], TIPS["mandible_R"]
        cut = fc(Cut(base, tip - base, 0.03, 0.012))
        parts["mandible_" + side] = (flood(graph, f(tip), cut, within=head, limit=capsule([f(base), f(tip)], 0.024)), cut)

        root, tip = JOINTS["wing_R"], TIPS["wing_R"]
        cut = fc(Cut(root + V((0.012, 0, 0)), V((1, 0, 0.15)), 0.07, 0.02))
        parts["wing_" + side] = (flood(graph, f(tip), cut, limit=lambda p: abs(p.x) > 0.07), cut)

        hinge, tip = JOINTS["elytron_R"], TIPS["elytron_R"]
        cut = fc(Cut(hinge + V((0.012, 0, 0.008)), V((0.8, 0, 0.6)), 0.085, 0.02))
        parts["elytron_" + side] = (flood(graph, f(tip), cut, limit=lambda p: abs(p.x) > 0.03 and p.z > 0.2), cut)

        # Legs, from the tip inwards: claw, then claw + shin, then the whole leg kept inside a thin capsule so it
        # cannot creep onto the belly.
        for row in "FMB":
            upper, lower, claw = (f"leg_{row}R_{part}" for part in ("upper", "lower", "claw"))
            hip, knee, ankle, tip = JOINTS[upper], JOINTS[lower], JOINTS[claw], TIPS[claw]
            ankle_cut = fc(Cut(ankle, tip - knee, 0.035, 0.012))
            knee_cut = fc(Cut(knee, ankle - hip, 0.045, 0.016))
            hip_cut = fc(Cut(hip, knee - hip, 0.055, 0.02))
            claw_set = flood(graph, f(tip), ankle_cut, limit=capsule([f(ankle), f(tip)], 0.06))
            shin_set = flood(graph, f(tip), knee_cut, limit=capsule([f(knee), f(ankle), f(tip)], 0.08))
            tube = capsule([f(p) for p in [hip] + VIA.get(upper, []) + [knee]], 0.035 if row == "B" else 0.045)
            whole = flood(graph, f(tip), hip_cut, limit=lambda p, tube=tube, shin=shin_set: tube(p) or graph.at(p) in shin)
            names = [n.replace(row + "R", row + side) for n in (upper, lower, claw)]
            parts[names[0]] = (whole, hip_cut)
            parts[names[1]] = (shin_set, knee_cut)
            parts[names[2]] = (claw_set, ankle_cut)
    return parts


def weights_from_parts(graph, parts):
    """Each part takes its vertices over from its parent bone across the blend zone of its cut."""
    w = [{"body": 1.0} for _ in graph.pos]
    for bone in BONE_ORDER:                     # parents come first
        if bone not in parts:
            continue
        region, cut = parts[bone]
        parent = PARENT[bone]
        for i in region:
            have = w[i].get(parent, 0.0)
            if have <= 0.0:
                continue
            t = cut.weight(graph.pos[i])
            w[i][bone] = w[i].get(bone, 0.0) + have * t
            w[i][parent] = have * (1 - t)
    return w


def build_armature(obj, graph, weights):
    arm = bpy.data.armatures.new("BugRig")
    rig = bpy.data.objects.new("BugRig", arm)
    bpy.context.scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    for name in BONE_ORDER:
        b = arm.edit_bones.new(name)
        b.head = rest_position(name)
        b.tail = b.head + V((0, 0.04, 0))       # +Y with zero roll == identity rest orientation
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
# Animation. A pose is a body transform, a few direct rotations (head, abdomen, wings, wing covers) and for every
# leg a claw-tip target; legs are solved with IK (thigh + shin reach the ankle, the claw gets its own direction).
# ----------------------------------------------------------------------------------------------------------------

def rot(axis, degrees):
    return Quaternion(axis, math.radians(degrees))


def pitch_up(degrees):          # head rises
    return rot(X, -degrees)


def mirror_q(q):
    return Quaternion((q.w, q.x, -q.y, -q.z))


def wing_q(flap, sweep=0.0, twist=0.0):
    """Right wing: flap > 0 raises the tip, sweep > 0 swings it back along the body, twist turns the leading edge."""
    return rot(Z, sweep) @ rot(Y, -flap) @ rot(X, twist)


def smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3 - 2 * t)


EASE = {
    "linear": lambda t: t,
    "smooth": smooth,
    "in": lambda t: t * t,                      # accelerating: a strike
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


class Pose:
    def __init__(self):
        self.body_rot = Quaternion()
        self.body_pivot = rest_position("body")       # the body rotates about this point (armature space)
        self.body_shift = V((0, 0, 0))
        self.head = Quaternion()
        self.jaw = 0.0                                # mandibles opening, degrees
        self.abdomen = Quaternion()
        self.wing = {"R": Quaternion(), "L": Quaternion()}
        self.elytron = {"R": Quaternion(), "L": Quaternion()}
        self.legs = {leg: {"space": "parent"} for leg in LEGS}
        self.reach_error = 0.0
        self.reach = {}

    # -- authoring helpers -----------------------------------------------------------------------------------
    def wings(self, q):
        self.wing = {"R": q, "L": mirror_q(q)}

    def covers(self, q):
        self.elytron = {"R": q, "L": mirror_q(q)}

    def hang(self, leg, tip=None, claw=None, pole=None):
        """Leg carried by the body: targets given for the right side, in the rest frame of the body."""
        m = mirror if leg[1] == "L" else (lambda v: v)
        self.legs[leg] = {"space": "parent", "tip": m(tip) if tip else None, "claw": m(claw) if claw else None,
                          "pole": m(pole) if pole else None}

    def plant(self, leg, tip, claw=None, pole=None):
        """Leg holding on to the world: targets given for the right side, in root space."""
        m = mirror if leg[1] == "L" else (lambda v: v)
        self.legs[leg] = {"space": "root", "tip": m(tip), "claw": m(claw) if claw else None,
                          "pole": m(pole) if pole else None}

    # -- solving ---------------------------------------------------------------------------------------------
    def frames(self):
        body0, abd0 = rest_position("body"), rest_position("abdomen")
        rb = self.body_rot
        pb = self.body_pivot + rb @ (body0 - self.body_pivot) + self.body_shift
        ra = rb @ self.abdomen
        pa = pb + rb @ (abd0 - body0)
        return {"body": (rb, pb, body0), "abdomen": (ra, pa, abd0)}

    def resolve_leg(self, leg, frames):
        """-> (claw tip, claw rotation, knee direction hint), all in root space."""
        spec = self.legs[leg]
        if spec["space"] == "resolved":
            return spec["tip"], spec["claw"], spec["pole"]
        upper, lower, claw = LEGS[leg]
        h0, k0, a0, t0 = rest_position(upper), rest_position(lower), rest_position(claw), tip_position(claw)
        c0 = t0 - a0
        reach0 = (a0 - h0).normalized()
        pole0 = (k0 - h0) - (k0 - h0).dot(reach0) * reach0
        rp, pp, p0 = frames[PARENT[upper]]
        tip, claw_dir, pole = spec.get("tip"), spec.get("claw"), spec.get("pole")
        bend = c0.rotation_difference(claw_dir) if claw_dir else Quaternion()
        if spec["space"] == "parent":
            return pp + rp @ ((tip or t0) - p0), rp @ bend, rp @ (pole or pole0)
        return tip, bend, pole or (rp @ pole0)

    def solve(self):
        """-> {bone: (location or None, local rotation)}"""
        frames = self.frames()
        rb, pb, body0 = frames["body"]
        out = {"body": (pb - body0, rb.copy()), "head": (None, self.head.copy()), "abdomen": (None, self.abdomen.copy())}
        out["mandible_R"] = (None, rot(Y, -self.jaw))
        out["mandible_L"] = (None, rot(Y, self.jaw))
        for side in "RL":
            out["wing_" + side] = (None, self.wing[side].copy())
            out["elytron_" + side] = (None, self.elytron[side].copy())
        self.reach_error = 0.0
        for leg, (upper, lower, claw) in LEGS.items():
            h0, k0, a0, t0 = rest_position(upper), rest_position(lower), rest_position(claw), tip_position(claw)
            rp, pp, p0 = frames[PARENT[upper]]
            hip = pp + rp @ (h0 - p0)
            tip, qc, pole = self.resolve_leg(leg, frames)
            ankle = tip - qc @ (t0 - a0)
            thigh, shin = k0 - h0, a0 - k0
            l1, l2 = thigh.length, shin.length
            c = ankle - hip
            d = min(max(c.length, abs(l1 - l2) + 1e-4), l1 + l2 - 1e-4)
            self.reach[leg] = abs(c.length - d)
            self.reach_error = max(self.reach_error, self.reach[leg])
            u = c.normalized()
            side_dir = pole - pole.dot(u) * u
            if side_dir.length < 1e-6:
                side_dir = Z - Z.dot(u) * u
            side_dir.normalize()
            cos_a = (l1 * l1 + d * d - l2 * l2) / (2 * l1 * d)
            sin_a = math.sqrt(max(0.0, 1 - cos_a * cos_a))
            knee = hip + u * (l1 * cos_a) + side_dir * (l1 * sin_a)
            # Joints swing without twisting: each segment takes the shortest turn from where its parent leaves it.
            q1 = (rp @ thigh).rotation_difference(knee - hip) @ rp
            q2 = (q1 @ shin).rotation_difference(hip + u * d - knee) @ q1
            out[upper] = (None, rp.inverted() @ q1)
            out[lower] = (None, q1.inverted() @ q2)
            out[claw] = (None, q2.inverted() @ qc)
        return out


def blend(a, b, k):
    """Pose between two poses (k = 0 -> a, k = 1 -> b)."""
    if k <= 0.0:
        return a
    if k >= 1.0:
        return b
    fa, fb = a.frames(), b.frames()
    out = Pose()
    out.body_rot = a.body_rot.slerp(b.body_rot, k)
    out.body_pivot = rest_position("body")
    out.body_shift = fa["body"][1].lerp(fb["body"][1], k) - rest_position("body")
    out.head = a.head.slerp(b.head, k)
    out.jaw = a.jaw + (b.jaw - a.jaw) * k
    out.abdomen = a.abdomen.slerp(b.abdomen, k)
    for side in "RL":
        out.wing[side] = a.wing[side].slerp(b.wing[side], k)
        out.elytron[side] = a.elytron[side].slerp(b.elytron[side], k)
    for leg in LEGS:
        ta, qa, pa = a.resolve_leg(leg, fa)
        tb, qb, pb = b.resolve_leg(leg, fb)
        out.legs[leg] = {"space": "resolved", "tip": ta.lerp(tb, k), "claw": qa.slerp(qb, k), "pole": pa.lerp(pb, k)}
    return out


# ---- Building blocks ------------------------------------------------------------------------------------------

WING_BEAT = 3               # frames per wing beat (10 Hz at 30 fps)
FOLDED_WING = (-6.0, 70.0, -10.0)       # flap, sweep, twist of a wing laid back along the body
FOLDED_COVER = wing_q(-26.0, 20.0)      # wing covers lowered over the back

PERCH_DROP = 0.062          # how far the body sinks from its flight height when the bug sits on its legs
PERCH_FEET = {              # claw tips on the surface (right side)
    "F": V((0.122, -0.172, 0.0)),
    "M": V((0.190, -0.040, 0.0)),
    "B": V((0.170, 0.205, 0.0)),
}
PERCH_KNEE = {"F": V((0.5, -0.35, 1.0)), "M": V((0.45, 0.0, 1.0)), "B": V((0.35, 0.35, 1.0))}
PERCH_CLAW = {"F": V((0.15, 0.1, -1.0)), "M": V((-0.1, 0.25, -1.0)), "B": V((0.0, 0.4, -1.0))}


def perched(drop=PERCH_DROP, feet=None):
    """Sitting on a surface (the root's ground plane): six claws down, wings laid back."""
    pose = Pose()
    pose.body_shift = V((0, 0, -drop))
    pose.wings(wing_q(*FOLDED_WING))
    pose.covers(FOLDED_COVER)
    pose.abdomen = rot(X, -4)
    for leg in LEGS:
        tip = (feet or PERCH_FEET)[leg[0]]
        pose.plant(leg, tip, claw=PERCH_CLAW[leg[0]], pole=PERCH_KNEE[leg[0]])
    return pose


DIVE_FEET = {               # claw tips thrust ahead of the body (right side, body frame)
    "F": JOINTS["leg_FR_upper"] + V((0.035, -0.172, -0.020)),
    "M": JOINTS["leg_MR_upper"] + V((0.085, -0.190, -0.045)),
    "B": JOINTS["leg_BR_upper"] + V((0.105, -0.185, -0.105)),
}
DIVE_CLAW = {"F": V((0.1, -1.0, -0.12)), "M": V((0.1, -1.0, -0.25)), "B": V((0.0, -0.85, -0.5))}
DIVE_KNEE = {"F": V((0.5, 0.2, 1.0)), "M": V((0.6, 0.2, 1.0)), "B": V((0.5, 0.2, 1.0))}


def diving(p):
    """Stooping on a target: nose down, wings swept back and buzzing, all claws thrust forward."""
    w = 2 * math.pi * p
    beat = w * 4                                      # 4 wing beats in the 12-frame loop
    pose = Pose()
    pose.body_rot = pitch_up(-27 + 1.5 * math.sin(w))
    pose.body_shift = V((0, 0, 0.005 * math.sin(w)))
    pose.head = pitch_up(12)
    pose.jaw = 22 + 6 * math.sin(2 * w)
    pose.abdomen = rot(X, 7 + 2 * math.sin(w + 1.0))
    pose.wings(wing_q(27 + 10 * math.sin(beat), 38, 9 * math.cos(beat)))
    pose.covers(wing_q(9 + 2.5 * math.sin(beat + 1.0), 14))
    for leg in LEGS:
        grab = 0.012 * math.sin(w + (0.0 if leg[1] == "R" else math.pi) + "FMB".index(leg[0]) * 0.9)
        pose.hang(leg, DIVE_FEET[leg[0]] + V((0, -grab, grab * 0.5)), claw=DIVE_CLAW[leg[0]], pole=DIVE_KNEE[leg[0]])
    return pose


# ---- Fly: hovering/cruising loop -------------------------------------------------------------------------------

FLY_FRAMES = 24             # 0.8 s, 8 wing beats


def fly_pose(p):
    w = 2 * math.pi * p
    beat = w * (FLY_FRAMES / WING_BEAT)
    pose = Pose()
    pose.body_shift = V((0.004 * math.sin(w + 1.0), 0.0, 0.012 * math.sin(w)))
    pose.body_rot = rot(Y, 2.5 * math.sin(w + 2.0)) @ pitch_up(7 + 2.0 * math.sin(w + 0.8))
    pose.head = pitch_up(-5 + 2.0 * math.sin(w + 2.5))
    pose.jaw = 4 + 3 * math.sin(2 * w)
    pose.abdomen = rot(X, -9 - 4 * math.sin(w + 1.5))                  # the heavy tail hangs and bobs
    pose.wings(wing_q(6 + 34 * math.sin(beat), 4, 16 * math.cos(beat)))
    pose.covers(wing_q(1.5 + 2.5 * math.sin(beat + 1.2), 0))
    for leg in LEGS:
        phase = w + "FMB".index(leg[0]) * 1.1 + (0.0 if leg[1] == "R" else 0.7)
        tuck = {"F": V((-0.010, 0.012, 0.020)), "M": V((-0.012, 0.0, 0.016)), "B": V((-0.010, -0.015, 0.012))}[leg[0]]
        sway = V((0.0, 0.010 * math.sin(phase), 0.006 * math.sin(phase + 1.3)))
        pose.hang(leg, tip_position(LEGS[leg[0] + "R"][2]) + tuck + sway)
    return pose


# ---- DiveAttack: loop held while the bug stoops on its target -------------------------------------------------

DIVE_FRAMES = 12            # 0.4 s


def dive_attack_pose(p):
    return diving(p)


# ---- DiveLatch: one shot. Out of the dive, flare, grab the surface with the claws, slam in and settle. --------

LATCH_FRAMES = 27           # 0.9 s; the claws touch at frame 8, the pose is settled from frame 21 on
LATCH_TOUCH = 8 / 27


def dive_latch_pose(p):
    touch = LATCH_TOUCH
    air = blend(diving(0.0), flare_pose(p), smooth(p / (touch * 0.75)))
    ground = landing_pose(p)
    return blend(air, ground, EASE["in"](min(1.0, p / touch)) if p < touch else 1.0)


def flare_pose(p):
    """Braking before the surface: nose up, wings wide and beating hard, claws reaching for the surface."""
    beat = 2 * math.pi * p * (LATCH_FRAMES / 4)        # heavier, slower beats: 4 frames each
    pose = Pose()
    pose.body_rot = pitch_up(7)
    pose.body_shift = V((0, 0.008, -0.028))
    pose.head = pitch_up(-8)
    pose.jaw = 16
    pose.abdomen = rot(X, -12)
    pose.wings(wing_q(12 + 40 * math.sin(beat), -8, 22 * math.cos(beat)))
    pose.covers(wing_q(8, -4))
    for leg in LEGS:
        reach = PERCH_FEET[leg[0]] + V((0.015, -0.02, 0.05))
        pose.plant(leg, reach, claw=V((0.2, -0.45, -1.0)), pole=PERCH_KNEE[leg[0]])
    return pose


def landing_pose(p):
    """From the touch on: claws dig in, the body slams down, rebounds and settles; wings fold."""
    t = (p - LATCH_TOUCH) / (1 - LATCH_TOUCH)          # 0 at the touch, 1 at the end
    pose = perched()
    sink = track(t, [(0.0, 0.034, "linear"), (0.22, -0.016, "out"), (0.48, 0.008, "smooth"), (0.78, 0.0, "smooth")])
    lurch = track(t, [(0.0, 0.008, "linear"), (0.22, -0.022, "out"), (0.50, 0.006, "smooth"), (0.80, 0.0, "smooth")])
    nod = track(t, [(0.0, 7.0, "linear"), (0.22, -3.0, "out"), (0.50, 2.0, "smooth"), (0.82, 0.0, "smooth")])
    pose.body_pivot = V((0.0, 0.0, 0.0))
    pose.body_rot = pitch_up(nod)
    pose.body_shift = V((0, lurch, -PERCH_DROP + sink))
    pose.head = pitch_up(track(t, [(0.0, -8.0, "linear"), (0.25, 10.0, "out"), (0.55, -3.0, "smooth"), (0.85, 0.0, "smooth")]))
    pose.jaw = track(t, [(0.0, 16.0, "linear"), (0.3, 4.0, "smooth"), (1.0, 0.0, "smooth")])
    pose.abdomen = rot(X, track(t, [(0.0, -12.0, "linear"), (0.26, 14.0, "out"), (0.55, -9.0, "smooth"), (0.85, -4.0, "smooth")]))
    fold = smooth((t - 0.12) / 0.6)
    flutter = (1 - fold) * math.sin(2 * math.pi * t * 6)
    open_wing = wing_q(18 + 30 * flutter, -4, 14 * flutter)
    pose.wings(open_wing.slerp(wing_q(*FOLDED_WING), fold) @ rot(Y, -7 * math.sin(math.pi * fold) * flutter))
    pose.covers(wing_q(8, -4).slerp(FOLDED_COVER, smooth((t - 0.05) / 0.55)))
    dig = smooth(t / 0.3)
    for leg in LEGS:
        claw = V((0.2, -0.45, -1.0)).lerp(PERCH_CLAW[leg[0]], dig)
        pose.plant(leg, PERCH_FEET[leg[0]], claw=claw, pole=PERCH_KNEE[leg[0]])
    return pose


# ---- AttackGround: sitting on a horizontal surface. Rears up, then stabs with the front claws and bites. ------

GROUND_FRAMES = 30          # 1.0 s loop; starts and ends in the perched pose


def attack_ground_pose(p):
    pose = perched()
    pose.body_pivot = V((0.0, 0.05, 0.02))                       # rocks back over the middle and hind legs
    rear = track(p, [(0.0, 0.0, "smooth"), (0.28, 13.0, "smooth"), (0.34, 11.5, "linear"), (0.44, -3.0, "in"),
                     (0.56, -1.0, "out"), (1.0, 0.0, "smooth")])
    lunge = track(p, [(0.0, 0.0, "smooth"), (0.28, 0.020, "smooth"), (0.34, 0.018, "linear"), (0.44, -0.045, "in"),
                      (0.58, -0.030, "out"), (1.0, 0.0, "smooth")])
    lift = track(p, [(0.0, 0.0, "smooth"), (0.28, 0.004, "smooth"), (0.44, 0.0, "in"), (0.6, 0.003, "out"), (1.0, 0.0, "smooth")])
    pose.body_rot = pitch_up(rear)
    pose.body_shift = V((0, lunge, -PERCH_DROP + lift))
    pose.head = pitch_up(track(p, [(0.0, 0.0, "smooth"), (0.26, 16.0, "smooth"), (0.34, 14.0, "linear"), (0.45, -11.0, "in"),
                                   (0.54, -3.0, "out"), (0.62, -9.0, "smooth"), (1.0, 0.0, "smooth")]))
    pose.jaw = track(p, [(0.0, 0.0, "smooth"), (0.28, 30.0, "smooth"), (0.36, 30.0, "linear"), (0.45, -5.0, "in"),
                         (0.54, 10.0, "out"), (0.62, -3.0, "smooth"), (1.0, 0.0, "smooth")])
    pose.abdomen = rot(X, track(p, [(0.0, -4.0, "smooth"), (0.28, -14.0, "smooth"), (0.45, 10.0, "in"), (0.65, 2.0, "out"), (1.0, -4.0, "smooth")]))
    # wings flick half open as it rears and buzz through the strike
    spread = track(p, [(0.0, 0.0, "smooth"), (0.26, 0.55, "smooth"), (0.48, 0.45, "linear"), (0.8, 0.0, "smooth")])
    buzz = spread * math.sin(2 * math.pi * p * (GROUND_FRAMES / WING_BEAT))
    pose.wings(wing_q(*FOLDED_WING).slerp(wing_q(20, 30, 0), spread) @ rot(Y, -22 * buzz))
    pose.covers(FOLDED_COVER.slerp(wing_q(4, 4), spread))

    for leg, delay in (("FR", 0.0), ("FL", 0.025)):               # the left claw lands a beat later
        q = p - delay if 0.1 < p < 0.9 else p
        home = PERCH_FEET["F"]
        tip = track(q, [(0.0, home, "smooth"), (0.12, home + V((0.01, 0.01, 0.045)), "in"),
                        (0.30, V((0.150, -0.160, 0.170)), "out"), (0.36, V((0.150, -0.165, 0.175)), "linear"),
                        (0.45, V((0.088, -0.266, 0.006)), "in"), (0.58, V((0.092, -0.256, 0.0)), "out"),
                        (0.80, home + V((0.0, -0.02, 0.035)), "smooth"), (1.0, home, "smooth")])
        claw = track(q, [(0.0, PERCH_CLAW["F"], "smooth"), (0.30, V((0.25, -0.9, -0.3)), "smooth"), (0.36, V((0.25, -0.9, -0.3)), "linear"),
                         (0.45, V((0.0, -0.55, -0.85)), "in"), (0.60, V((0.0, -0.25, -1.0)), "out"), (1.0, PERCH_CLAW["F"], "smooth")])
        pose.plant(leg, tip, claw=claw, pole=PERCH_KNEE["F"])
    return pose


# ---- AttackWall: clinging to a vertical surface (root up = wall normal, root forward = up the wall). ----------
# All six claws stay hooked in; the bug hauls its body off the wall and hammers its head into it twice.

WALL_FRAMES = 27            # 0.9 s loop
WALL_FEET = {"F": V((0.112, -0.165, 0.0)), "M": V((0.195, -0.040, 0.0)), "B": V((0.165, 0.200, 0.0))}


def clinging():
    """Hanging on a wall: lower and further 'down the wall' than the perched pose, front claws reaching up."""
    pose = perched(drop=PERCH_DROP + 0.006, feet=WALL_FEET)
    pose.body_shift += V((0, 0.010, 0))
    pose.abdomen = rot(X, 5)                                     # the tail sags along the wall
    return pose


def attack_wall_pose(p):
    pose = clinging()
    base = pose.body_shift.copy()
    pose.body_pivot = V((0.0, 0.10, 0.0))
    haul = track(p, [(0.0, 0.0, "smooth"), (0.16, 7.0, "smooth"), (0.25, -3.0, "in"), (0.30, -1.5, "out"),
                     (0.42, 9.0, "smooth"), (0.51, -4.0, "in"), (0.60, -2.5, "out"), (1.0, 0.0, "smooth")])
    out = track(p, [(0.0, 0.0, "smooth"), (0.16, 0.004, "smooth"), (0.25, -0.004, "in"), (0.42, 0.006, "smooth"),
                    (0.51, -0.006, "in"), (0.62, -0.003, "out"), (1.0, 0.0, "smooth")])
    up = track(p, [(0.0, 0.0, "smooth"), (0.16, 0.008, "smooth"), (0.25, -0.012, "in"), (0.42, 0.010, "smooth"),
                   (0.51, -0.016, "in"), (0.62, -0.010, "out"), (1.0, 0.0, "smooth")])
    pose.body_rot = pitch_up(haul)
    pose.body_shift = base + V((0, up, out))
    pose.head = pitch_up(track(p, [(0.0, 0.0, "smooth"), (0.15, 18.0, "smooth"), (0.25, -14.0, "in"), (0.31, -6.0, "out"),
                                   (0.41, 20.0, "smooth"), (0.51, -18.0, "in"), (0.58, -8.0, "out"), (0.66, -15.0, "smooth"),
                                   (1.0, 0.0, "smooth")]))
    pose.jaw = track(p, [(0.0, 0.0, "smooth"), (0.15, 26.0, "smooth"), (0.25, -3.0, "in"), (0.41, 28.0, "smooth"),
                         (0.51, -5.0, "in"), (0.58, 12.0, "out"), (0.66, -3.0, "smooth"), (1.0, 0.0, "smooth")])
    pose.abdomen = rot(X, track(p, [(0.0, 5.0, "smooth"), (0.16, -8.0, "smooth"), (0.25, 13.0, "in"), (0.42, -10.0, "smooth"),
                                    (0.51, 16.0, "in"), (0.70, 8.0, "out"), (1.0, 5.0, "smooth")]))
    # short bursts of wing-buzz keep it balanced at each blow
    spread = track(p, [(0.0, 0.0, "smooth"), (0.14, 0.45, "smooth"), (0.30, 0.25, "smooth"), (0.42, 0.6, "smooth"),
                       (0.56, 0.4, "linear"), (0.85, 0.0, "smooth")])
    buzz = spread * math.sin(2 * math.pi * p * (WALL_FRAMES / WING_BEAT))
    pose.wings(wing_q(*FOLDED_WING).slerp(wing_q(18, 32, 0), spread) @ rot(Y, -24 * buzz))
    pose.covers(FOLDED_COVER.slerp(wing_q(2, 6), spread * 0.8))
    return pose


# ---- TakeOffGround / TakeOffWall: one shot from the perched (or clinging) pose to the first frame of Fly. -------
# Wing covers spring open and the wings unfold, the bug crouches, then pushes off with all six legs; once the claws
# let go the legs swing down into the flight pose. The root stays on the surface until the push ends (TAKEOFF_PUSH):
# the body rising off the surface is in the clip, flying away from it is the game's job.

TAKEOFF_FRAMES = 24         # 0.8 s, the same length as the Fly loop, so its phase runs on into Fly without a seam
TAKEOFF_PUSH = 9 / 24       # the claws let go here


def takeoff_pose(p, start):
    base = start()
    drop = -base.body_shift.z
    q = p % 1.0                                         # Fly phase: reaches Fly's frame 0 at the last frame
    beat = 2 * math.pi * q * (FLY_FRAMES / WING_BEAT)
    fly = fly_pose(q)
    hard = wing_q(12 + 44 * math.sin(beat), -2, 20 * math.cos(beat))          # bigger strokes to lift off
    beating = hard.slerp(fly.wing["R"], smooth((p - 0.55) / 0.4))
    wing = wing_q(*FOLDED_WING).slerp(beating, smooth(p / 0.3))
    covers = FOLDED_COVER.slerp(fly.elytron["R"], smooth(p / 0.2))

    # On the surface: crouch, then straighten the legs and spring up to flight height.
    ground = start()
    rise = track(p, [(0.0, 0.0, "smooth"), (0.2, -0.018, "out"), (0.26, -0.018, "linear"), (TAKEOFF_PUSH, drop + 0.008, "in")])
    ground.body_shift = base.body_shift + V((0, 0, rise))
    ground.body_rot = pitch_up(track(p, [(0.0, 0.0, "smooth"), (0.22, 6.0, "smooth"), (TAKEOFF_PUSH, 10.0, "in")]))
    ground.head = pitch_up(track(p, [(0.0, 0.0, "smooth"), (0.22, -8.0, "smooth"), (TAKEOFF_PUSH, 4.0, "in")]))
    ground.jaw = track(p, [(0.0, 0.0, "smooth"), (0.3, 8.0, "smooth")])
    ground.abdomen = base.abdomen.slerp(rot(X, 6), smooth(p / TAKEOFF_PUSH))
    ground.wings(wing)
    ground.covers(covers)

    # In the air: the flight pose, still beating hard; the legs trail after the push for a moment.
    air = fly_pose(q)
    air.wings(beating)
    air.covers(fly.elytron["R"])
    pose = blend(ground, air, smooth((p - (TAKEOFF_PUSH - 0.04)) / 0.32))
    pose.wings(wing)
    pose.covers(covers)
    return pose


def takeoff_ground_pose(p):
    return takeoff_pose(p, perched)


def takeoff_wall_pose(p):
    return takeoff_pose(p, clinging)


# name, frames, pose function, loops
CLIPS = [
    ("Fly", FLY_FRAMES, fly_pose, True),
    ("DiveAttack", DIVE_FRAMES, dive_attack_pose, True),
    ("DiveLatch", LATCH_FRAMES, dive_latch_pose, False),
    ("AttackGround", GROUND_FRAMES, attack_ground_pose, True),
    ("AttackWall", WALL_FRAMES, attack_wall_pose, True),
    ("TakeOffGround", TAKEOFF_FRAMES, takeoff_ground_pose, False),
    ("TakeOffWall", TAKEOFF_FRAMES, takeoff_wall_pose, False),
]


def clip_phase(frame, frames, loops):
    return (frame % frames) / frames if loops else frame / frames


def apply_pose(rig, solved):
    for name, (loc, quat) in solved.items():
        pb = rig.pose.bones[name]
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = quat
        pb.location = loc if loc is not None else V((0, 0, 0))


def bake_clips(rig):
    bpy.context.scene.render.fps = FPS
    rig.animation_data_create()
    for name, frames, pose_at, loops in CLIPS:
        action = bpy.data.actions.new(name)
        rig.animation_data.action = action
        last = {}
        worst = 0.0
        legs_worst = {}
        for f in range(frames + 1):
            pose = pose_at(clip_phase(f, frames, loops))      # a loop's last frame repeats its first
            solved = pose.solve()
            worst = max(worst, pose.reach_error)
            for leg, err in pose.reach.items():
                if err > legs_worst.get(leg, (0.0, 0))[0]:
                    legs_worst[leg] = (err, f)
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
        print(f"CLIP {name}: {frames} frames, {frames / FPS:.2f} s, {'loop' if loops else 'one shot'}, worst unreachable target {worst:.4f} "
              + " ".join(f"{leg}:{e:.3f}@{f}" for leg, (e, f) in legs_worst.items() if e > 0.004))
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
    for nla in rig.animation_data.nla_tracks:
        nla.mute = False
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
    for nla in rig.animation_data.nla_tracks:
        nla.mute = True
    print("EXPORTED", OUT_GLB, os.path.getsize(OUT_GLB))


# ----------------------------------------------------------------------------------------------------------------
# Debug renders
# ----------------------------------------------------------------------------------------------------------------

def bone_colour(name):
    if name == "body":
        return (0.55, 0.55, 0.55)
    fixed = {"head": (0.95, 0.85, 0.2), "abdomen": (0.3, 0.7, 0.75), "mandible": (0.1, 0.9, 0.9),
             "elytron": (0.85, 0.35, 0.1), "wing": (0.9, 0.3, 0.9),
             "upper": (0.9, 0.2, 0.2), "lower": (0.2, 0.85, 0.3), "claw": (0.2, 0.3, 0.95)}
    for key, colour in fixed.items():
        if key in name:
            return colour
    return (1, 1, 1)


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

    def standard(self, prefix, ppu=1300):
        c = (0, 0, 0.2)
        self.shot(prefix + "_sideL.png", (0, -1, 0), (0, 0, 1), c, ppu)           # px = 700 - y*ppu, py = 550 - (z-0.2)*ppu
        self.shot(prefix + "_bottom.png", (1, 0, 0), (0, -1, 0), (0, 0, 0), ppu)  # px = 700 + x*ppu, py = 550 + y*ppu
        self.shot(prefix + "_top.png", (-1, 0, 0), (0, -1, 0), (0, 0, 0), ppu)    # px = 700 - x*ppu, py = 550 + y*ppu
        self.shot(prefix + "_front.png", (1, 0, 0), (0, 0, 1), c, ppu)            # px = 700 + x*ppu


def paint_weights(obj, graph, weights):
    me = obj.data
    attr = me.color_attributes.new("skin", "FLOAT_COLOR", "POINT")
    for v in me.vertices:
        col = V((0, 0, 0))
        for bone, value in weights[graph.of_vertex[v.index]].items():
            col += V(bone_colour(bone)) * value
        attr.data[v.index].color = (col.x, col.y, col.z, 1.0)
    me.color_attributes.active_color = attr
    me.color_attributes.render_color_index = me.color_attributes.find("skin")


def joint_markers():
    made = []
    for name in BONE_ORDER[1:]:
        bpy.ops.mesh.primitive_uv_sphere_add(radius=0.007, location=rest_position(name), segments=10, ring_count=5)
        made.append(bpy.context.object)
    return made


def report(graph, parts):
    for name in BONE_ORDER:
        if name not in parts or name.endswith("_L") or "L_" in name:
            continue
        region, cut = parts[name]
        ps = [graph.pos[i] for i in region]
        lo = [round(min(p[k] for p in ps), 3) for k in range(3)]
        hi = [round(max(p[k] for p in ps), 3) for k in range(3)]
        ring = [p for p in ps if abs(cut.coords(p)[0]) < cut.blend and cut.coords(p)[1] < cut.radius]
        centre = sum(ring, V((0, 0, 0))) / len(ring) if ring else None
        print(f"PART {name:13s} n={len(region):4d} lo={lo} hi={hi} ring={len(ring):3d} "
              f"centre={None if centre is None else [round(c, 3) for c in centre]}")


def render_sheets(rig, out_dir):
    import numpy as np
    os.makedirs(out_dir, exist_ok=True)
    shooter = Shooter(560, 440)
    shooter.shading.color_type = "TEXTURE"
    right34 = V((1, -0.8, 0)).normalized()
    back34 = (V((-0.8, -1, 0)).normalized() * 0.85 + Z * 0.5).normalized()
    views = {
        "side": (V((0, -1, 0)), V((0, 0, 1)), (0, 0, 0.2)),
        "front34": (right34, back34.cross(right34), (0, 0, 0.18)),
    }
    for name, frames, pose_at, loops in CLIPS:
        picks = [round(i * frames / 12) for i in range(12)]
        for view, (right, up, centre) in views.items():
            tiles = []
            for f in picks:
                apply_pose(rig, pose_at(clip_phase(f, frames, loops)).solve())
                bpy.context.view_layer.update()
                path = os.path.join(out_dir, f"_tmp_{name}_{view}_{f:02d}.png")
                shooter.shot(path, right, up, centre, ppu=480)
                img = bpy.data.images.load(path)
                w, h = img.size
                tiles.append(np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4))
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
    stills = (("perched", perched()), ("clinging", clinging()), ("dive", diving(0.0)), ("fly", fly_pose(0.1)),
              ("ground_rear", attack_ground_pose(0.32)), ("ground_hit", attack_ground_pose(0.47)),
              ("wall_hit", attack_wall_pose(0.52)), ("latch_touch", dive_latch_pose(LATCH_TOUCH)),
              ("takeoff_crouch", takeoff_ground_pose(0.24)), ("takeoff_push", takeoff_ground_pose(TAKEOFF_PUSH)),
              ("takeoff_wall_push", takeoff_wall_pose(TAKEOFF_PUSH)), ("takeoff_air", takeoff_ground_pose(0.6)))
    for label, pose in stills:
        apply_pose(rig, pose.solve())
        bpy.context.view_layer.update()
        big.shot(os.path.join(out_dir, f"big_{label}_34.png"), right34, back34.cross(right34), (0, 0, 0.18), ppu=1250)
        big.shot(os.path.join(out_dir, f"big_{label}_side.png"), V((0, -1, 0)), V((0, 0, 1)), (0, 0, 0.2), ppu=1250)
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
        obj.data.color_attributes.remove(obj.data.color_attributes["skin"])

    rig = build_armature(obj, graph, weights)
    bake_clips(rig)
    if DEBUG_DIR:
        render_sheets(rig, os.path.join(DEBUG_DIR, "sheets"))
    if not NO_EXPORT:
        export(obj, rig)
        bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    return obj, rig


if __name__ == "__main__":
    main()
