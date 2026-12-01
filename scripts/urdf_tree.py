#!/usr/bin/env python3
"""Shows and checks the link/joint tree of an exported robot, without ROS.

Reads a .urdf (or a .xacro, expanded with the `xacro` command or the xacro Python module) and

  * checks the tree: one root link, no cycles, no link with two parent joints, joint parents/children and mimic
    joints that exist, unique names, known joint types, readable origins, non-zero axes, limits on revolute and
    prismatic joints, link mass and inertia, and mesh files that exist;
  * prints the tree as text (like ROS check_urdf), and with --pdf draws it as a one-page PDF laid out like ROS
    urdf_to_graphviz: links as boxes, joints as blue ellipses between them, the joint origin (xyz, rpy) on the arrow
    from the parent link to the joint; links and joints with problems are drawn red (error) or orange (warning) and
    the problems are listed under the tree.

Exit code: 0 no error (warnings allowed); 1 at least one error, or the file could not be read; 2 bad command line.
Standard library only.

Examples:
  python scripts/urdf_tree.py robot.urdf
  python scripts/urdf_tree.py robot.urdf --pdf robot_tree.pdf
  python scripts/urdf_tree.py robot.xacro --pdf robot_tree.pdf --lang zh-TW
  python scripts/urdf_tree.py --examples          # check every committed examples/**/urdf/*.urdf
"""
import argparse
import glob
import math
import re
import os
import subprocess
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)

EXIT_OK, EXIT_ERROR = 0, 1
ERROR, WARNING = "error", "warning"
JOINT_TYPES = ("revolute", "continuous", "prismatic", "fixed", "floating", "planar")
MOVING = ("revolute", "continuous", "prismatic", "planar")
NEEDS_LIMIT = ("revolute", "prismatic")
TOLERANCE = 1e-9

# ------------------------------------------------------------------------------------------------ messages

MESSAGES = {
    "en": {
        "read_error": "cannot read the file: {detail}",
        "not_robot": "the root element is <{tag}>, not <robot>",
        "empty_name": "a {what} has no name",
        "duplicate_link": "link name \"{name}\" is used {count} times",
        "duplicate_joint": "joint name \"{name}\" is used {count} times",
        "unknown_type": "joint type \"{type}\" is not one of " + ", ".join(JOINT_TYPES),
        "missing_parent_tag": "joint has no <parent link=...>",
        "missing_child_tag": "joint has no <child link=...>",
        "missing_link": "{role} link \"{link}\" does not exist",
        "self_joint": "parent and child are the same link \"{link}\"",
        "two_parents": "link \"{link}\" is the child of {count} joints: {joints}",
        "no_root": "no root link: every link is the child of a joint (the joints form a cycle)",
        "many_roots": "{count} root links ({links}); a robot has exactly one",
        "cycle": "links {links} form a cycle and cannot be reached from the root",
        "bad_number": "{where}: \"{text}\" is not {count} numbers",
        "zero_axis": "axis is zero",
        "axis_not_unit": "axis length is {length:.6g}, not 1",
        "default_axis": "moving joint has no <axis>; it turns about / slides along x (1 0 0)",
        "missing_limit": "{type} joint has no <limit>",
        "limit_attr": "<limit> has no {attr} (required)",
        "limit_order": "limit lower {lower:.6g} is greater than upper {upper:.6g}",
        "limit_zero_range": "limit lower = upper = {lower:.6g}: the joint cannot move",
        "limit_zero": "limit {attr} is 0",
        "mimic_missing": "mimic joint \"{joint}\" does not exist",
        "no_inertial": "link has visual or collision geometry but no <inertial> (no mass)",
        "bad_mass": "mass {mass:.6g} is not greater than 0",
        "no_mass": "<inertial> has no <mass value=...>",
        "inertia_missing": "<inertial> has no <inertia>",
        "inertia_not_pd": "inertia matrix is not positive definite",
        "inertia_triangle": "principal inertias {a:.6g}, {b:.6g}, {c:.6g} break the triangle inequality",
        "mesh_missing": "{part} mesh \"{filename}\" not found (looked at {path})",
        "mesh_unresolved": "{part} mesh \"{filename}\": package \"{package}\" not found next to the file",
    },
    "zh-TW": {
        "read_error": "無法讀取檔案：{detail}",
        "not_robot": "根元素是 <{tag}>，不是 <robot>",
        "empty_name": "有一個 {what} 沒有名稱",
        "duplicate_link": "link 名稱「{name}」用了 {count} 次",
        "duplicate_joint": "joint 名稱「{name}」用了 {count} 次",
        "unknown_type": "joint 類型「{type}」不是 " + "、".join(JOINT_TYPES) + " 之一",
        "missing_parent_tag": "joint 沒有 <parent link=...>",
        "missing_child_tag": "joint 沒有 <child link=...>",
        "missing_link": "{role} link「{link}」不存在",
        "self_joint": "parent 和 child 是同一個 link「{link}」",
        "two_parents": "link「{link}」是 {count} 個 joint 的 child：{joints}",
        "no_root": "沒有根 link：每個 link 都是某個 joint 的 child（joint 形成迴圈）",
        "many_roots": "有 {count} 個根 link（{links}），機器人只能有一個",
        "cycle": "link {links} 形成迴圈，從根走不到",
        "bad_number": "{where}：「{text}」不是 {count} 個數字",
        "zero_axis": "axis 是零向量",
        "axis_not_unit": "axis 長度是 {length:.6g}，不是 1",
        "default_axis": "會動的 joint 沒有 <axis>，會用預設的 x 方向 (1 0 0)",
        "missing_limit": "{type} joint 沒有 <limit>",
        "limit_attr": "<limit> 缺少必要的 {attr}",
        "limit_order": "limit 下限 {lower:.6g} 大於上限 {upper:.6g}",
        "limit_zero_range": "limit 下限 = 上限 = {lower:.6g}：joint 動不了",
        "limit_zero": "limit {attr} 是 0",
        "mimic_missing": "mimic 指向的 joint「{joint}」不存在",
        "no_inertial": "link 有外形（visual 或 collision）卻沒有 <inertial>（沒有質量）",
        "bad_mass": "質量 {mass:.6g} 不大於 0",
        "no_mass": "<inertial> 沒有 <mass value=...>",
        "inertia_missing": "<inertial> 沒有 <inertia>",
        "inertia_not_pd": "慣性矩陣不是正定",
        "inertia_triangle": "主慣性矩 {a:.6g}、{b:.6g}、{c:.6g} 不符合三角不等式",
        "mesh_missing": "{part} mesh「{filename}」找不到（找的位置：{path}）",
        "mesh_unresolved": "{part} mesh「{filename}」：檔案旁邊找不到 package「{package}」",
    },
}


class Finding(object):
    """One problem: level (error / warning), the link or joint it belongs to, a message code and its values."""

    def __init__(self, level, kind, name, code, /, **values):
        self.level, self.kind, self.name, self.code, self.values = level, kind, name, code, values

    def message(self, lang="en"):
        return MESSAGES[lang][self.code].format(**self.values)

    def target(self):
        return "%s %s" % (self.kind, self.name) if self.name else self.kind

    def __repr__(self):
        return "Finding(%s, %s, %r, %s)" % (self.level, self.kind, self.name, self.code)


# ------------------------------------------------------------------------------------------------ model

class Joint(object):
    def __init__(self, element):
        self.element = element
        self.name = element.get("name", "")
        self.type = element.get("type", "")
        parent, child = element.find("parent"), element.find("child")
        self.parent = parent.get("link") if parent is not None else None
        self.child = child.get("link") if child is not None else None


class Robot(object):
    """The links and joints of one <robot>, in file order, plus where the file is (to find meshes)."""

    def __init__(self, root, path):
        self.path = path
        self.name = root.get("name", "")
        self.links = [l for l in root.findall("link")]
        self.joints = [Joint(j) for j in root.findall("joint")]
        self.link_names = [l.get("name", "") for l in self.links]
        self.link_by_name = {}
        for link in self.links:
            self.link_by_name.setdefault(link.get("name", ""), link)
        self.joint_by_name = {}
        for joint in self.joints:
            self.joint_by_name.setdefault(joint.name, joint)

    def children(self):
        """parent link name -> joints whose parent it is, in file order."""
        result = {}
        for joint in self.joints:
            if joint.parent in self.link_by_name and joint.child in self.link_by_name:
                result.setdefault(joint.parent, []).append(joint)
        return result

    def parent_joints(self):
        """child link name -> joints whose child it is."""
        result = {}
        for joint in self.joints:
            if joint.child is not None:
                result.setdefault(joint.child, []).append(joint)
        return result

    def roots(self):
        parents = self.parent_joints()
        return [name for name in self.link_names if name and name not in parents]


def load(path):
    """Reads a .urdf, or expands a .xacro. Returns the <robot> element; raises ValueError on failure."""
    if path.lower().endswith(".xacro"):
        sys.path.insert(0, HERE)
        try:
            from check_xacro_equivalence import find_xacro
        finally:
            sys.path.pop(0)
        command = find_xacro()
        if command is None:
            raise ValueError("xacro is not installed (pip install xacro)")
        done = subprocess.run(command + [path], capture_output=True, text=True, timeout=300)
        if done.returncode != 0:
            raise ValueError("xacro exited %d: %s" % (done.returncode, done.stderr.strip()[:300]))
        text = done.stdout
    else:
        with open(path, "rb") as handle:
            text = handle.read()
    try:
        return ET.fromstring(text)
    except ET.ParseError as error:
        raise ValueError(str(error))


# ------------------------------------------------------------------------------------------------ numbers

def numbers(text, count):
    """'1 2 3' -> [1.0, 2.0, 3.0]; None when it is not exactly `count` finite numbers."""
    parts = (text or "").split()
    if len(parts) != count:
        return None
    try:
        values = [float(p) for p in parts]
    except ValueError:
        return None
    return values if all(math.isfinite(v) for v in values) else None


def number(text):
    values = numbers(text, 1)
    return values[0] if values else None


def principal_moments(m):
    """Eigenvalues of a symmetric 3x3 matrix (closed form), ascending."""
    p1 = m[0][1] ** 2 + m[0][2] ** 2 + m[1][2] ** 2
    q = (m[0][0] + m[1][1] + m[2][2]) / 3.0
    if p1 == 0:
        return sorted([m[0][0], m[1][1], m[2][2]])
    p2 = (m[0][0] - q) ** 2 + (m[1][1] - q) ** 2 + (m[2][2] - q) ** 2 + 2 * p1
    p = math.sqrt(p2 / 6.0)
    b = [[(m[i][j] - (q if i == j else 0.0)) / p for j in range(3)] for i in range(3)]
    det = (b[0][0] * (b[1][1] * b[2][2] - b[1][2] * b[2][1])
           - b[0][1] * (b[1][0] * b[2][2] - b[1][2] * b[2][0])
           + b[0][2] * (b[1][0] * b[2][1] - b[1][1] * b[2][0]))
    r = max(-1.0, min(1.0, det / 2.0))
    phi = math.acos(r) / 3.0
    e1 = q + 2 * p * math.cos(phi)
    e3 = q + 2 * p * math.cos(phi + 2 * math.pi / 3)
    return sorted([e1, 3 * q - e1 - e3, e3])


# ------------------------------------------------------------------------------------------------ meshes

def resolve_mesh(filename, urdf_path):
    """Returns (path, package) for a mesh filename. path is None when a package:// package is not found."""
    base = os.path.dirname(os.path.abspath(urdf_path))
    if filename.startswith("package://"):
        rest = filename[len("package://"):]
        package, _, relative = rest.partition("/")
        folder = base
        while True:
            if os.path.basename(folder) == package:
                return os.path.normpath(os.path.join(folder, relative)), package
            candidate = os.path.join(folder, package)
            if os.path.isdir(candidate):
                return os.path.normpath(os.path.join(candidate, relative)), package
            up = os.path.dirname(folder)
            if up == folder:
                break
            folder = up
        for root in os.environ.get("ROS_PACKAGE_PATH", "").split(os.pathsep):
            if root and os.path.isdir(os.path.join(root, package)):
                return os.path.normpath(os.path.join(root, package, relative)), package
        return None, package
    if filename.startswith("file://"):
        return os.path.normpath(filename[len("file://"):]), None
    return os.path.normpath(os.path.join(base, filename)), None


def meshes(link):
    """(part, filename) of every visual / collision mesh of a link; a file used by both is listed once."""
    parts = {}
    for part in ("visual", "collision"):
        for element in link.findall(part):
            mesh = element.find("geometry/mesh")
            if mesh is not None and mesh.get("filename"):
                names = parts.setdefault(mesh.get("filename"), [])
                if part not in names:
                    names.append(part)
    return [("/".join(names), filename) for filename, names in parts.items()]


# ------------------------------------------------------------------------------------------------ checks

def check(robot, check_meshes=True):
    """Returns the findings for a robot, errors and warnings, in a stable order."""
    findings = []

    def add(level, kind, name, code, /, **values):
        findings.append(Finding(level, kind, name, code, **values))

    for kind, names, code in (("link", robot.link_names, "duplicate_link"),
                              ("joint", [j.name for j in robot.joints], "duplicate_joint")):
        seen = {}
        for name in names:
            if not name:
                add(ERROR, kind, "", "empty_name", what=kind)
            seen[name] = seen.get(name, 0) + 1
        for name in names:
            if name and seen.get(name, 0) > 1:
                add(ERROR, kind, name, code, name=name, count=seen[name])
                seen[name] = 0

    for joint in robot.joints:
        check_joint(robot, joint, add)
    for link in robot.links:
        check_link(robot, link, add, check_meshes)
    check_tree(robot, add)
    return findings


def check_joint(robot, joint, add):
    name = joint.name
    if joint.type not in JOINT_TYPES:
        add(ERROR, "joint", name, "unknown_type", type=joint.type)
    for role, value, code in (("parent", joint.parent, "missing_parent_tag"),
                              ("child", joint.child, "missing_child_tag")):
        if value is None:
            add(ERROR, "joint", name, code)
        elif value not in robot.link_by_name:
            add(ERROR, "joint", name, "missing_link", role=role, link=value)
    if joint.parent is not None and joint.parent == joint.child:
        add(ERROR, "joint", name, "self_joint", link=joint.parent)

    origin = joint.element.find("origin")
    if origin is not None:
        for attribute in ("xyz", "rpy"):
            text = origin.get(attribute)
            if text is not None and numbers(text, 3) is None:
                add(ERROR, "joint", name, "bad_number", where="origin " + attribute, text=text, count=3)

    if joint.type in MOVING:
        axis = joint.element.find("axis")
        if axis is None:
            add(WARNING, "joint", name, "default_axis")
        else:
            values = numbers(axis.get("xyz"), 3)
            if values is None:
                add(ERROR, "joint", name, "bad_number", where="axis xyz", text=axis.get("xyz") or "", count=3)
            else:
                length = math.sqrt(sum(v * v for v in values))
                if length < TOLERANCE:
                    add(ERROR, "joint", name, "zero_axis")
                elif abs(length - 1.0) > 1e-6:
                    add(WARNING, "joint", name, "axis_not_unit", length=length)

    limit = joint.element.find("limit")
    if joint.type in NEEDS_LIMIT and limit is None:
        add(ERROR, "joint", name, "missing_limit", type=joint.type)
    if limit is not None and joint.type in MOVING:
        values = {}
        for attribute in ("lower", "upper", "effort", "velocity"):
            text = limit.get(attribute)
            if text is None:
                if attribute in ("effort", "velocity"):
                    add(ERROR, "joint", name, "limit_attr", attr=attribute)
                continue
            value = number(text)
            if value is None:
                add(ERROR, "joint", name, "bad_number", where="limit " + attribute, text=text, count=1)
            else:
                values[attribute] = value
        if joint.type in NEEDS_LIMIT:
            lower, upper = values.get("lower", 0.0), values.get("upper", 0.0)
            if lower > upper:
                add(ERROR, "joint", name, "limit_order", lower=lower, upper=upper)
            elif lower == upper:
                add(WARNING, "joint", name, "limit_zero_range", lower=lower)
        for attribute in ("effort", "velocity"):
            if values.get(attribute) == 0.0:
                add(WARNING, "joint", name, "limit_zero", attr=attribute)

    mimic = joint.element.find("mimic")
    if mimic is not None and mimic.get("joint") not in robot.joint_by_name:
        add(ERROR, "joint", name, "mimic_missing", joint=mimic.get("joint") or "")


def check_link(robot, link, add, check_meshes):
    name = link.get("name", "")
    inertial = link.find("inertial")
    if inertial is None:
        # A link without geometry is a frame (sensor mount, slot, tool point) and needs no mass.
        if link.find("visual") is not None or link.find("collision") is not None:
            add(WARNING, "link", name, "no_inertial")
    else:
        mass = inertial.find("mass")
        if mass is None or mass.get("value") is None:
            add(ERROR, "link", name, "no_mass")
        else:
            value = number(mass.get("value"))
            if value is None:
                add(ERROR, "link", name, "bad_number", where="mass", text=mass.get("value"), count=1)
            elif value <= 0:
                add(ERROR, "link", name, "bad_mass", mass=value)
        inertia = inertial.find("inertia")
        if inertia is None:
            add(ERROR, "link", name, "inertia_missing")
        else:
            keys = ("ixx", "ixy", "ixz", "iyy", "iyz", "izz")
            values = {}
            for key in keys:
                value = number(inertia.get(key))
                if value is None:
                    add(ERROR, "link", name, "bad_number", where="inertia " + key, text=inertia.get(key) or "",
                        count=1)
                values[key] = value
            if all(values[k] is not None for k in keys):
                matrix = [[values["ixx"], values["ixy"], values["ixz"]],
                          [values["ixy"], values["iyy"], values["iyz"]],
                          [values["ixz"], values["iyz"], values["izz"]]]
                moments = principal_moments(matrix)
                scale = max(abs(m) for m in moments) or 1.0
                if moments[0] <= TOLERANCE * scale:
                    add(ERROR, "link", name, "inertia_not_pd")
                else:
                    a, b, c = moments
                    if a + b < c * (1 - 1e-6):
                        add(WARNING, "link", name, "inertia_triangle", a=a, b=b, c=c)

    if check_meshes:
        for part, filename in meshes(link):
            path, package = resolve_mesh(filename, robot.path)
            if path is None:
                add(ERROR, "link", name, "mesh_unresolved", part=part, filename=filename, package=package)
            elif not os.path.isfile(path):
                add(ERROR, "link", name, "mesh_missing", part=part, filename=filename, path=path)


def check_tree(robot, add):
    for link, joints in robot.parent_joints().items():
        if link in robot.link_by_name and len(joints) > 1:
            add(ERROR, "link", link, "two_parents", link=link, count=len(joints),
                joints=", ".join(j.name for j in joints))
    roots = robot.roots()
    if robot.links and not roots:
        add(ERROR, "robot", robot.name, "no_root")
    elif len(roots) > 1:
        add(ERROR, "robot", robot.name, "many_roots", count=len(roots), links=", ".join(roots))
    unreachable = [n for n in robot.link_names if n and n not in reachable(robot)]
    in_cycle = [n for n in unreachable if not detached(robot, n)]
    if roots and in_cycle:
        add(ERROR, "robot", robot.name, "cycle", links=", ".join(in_cycle))


def detached(robot, name):
    """True when a link hangs below a joint whose parent link does not exist (already reported as missing)."""
    parents, seen = robot.parent_joints(), set()
    while name not in seen:
        seen.add(name)
        joints = parents.get(name)
        if not joints:
            return False
        parent = joints[0].parent
        if parent is None or parent not in robot.link_by_name:
            return True
        name = parent
    return False


def reachable(robot):
    children, seen, stack = robot.children(), set(), list(robot.roots())
    while stack:
        name = stack.pop()
        if name in seen:
            continue
        seen.add(name)
        stack.extend(j.child for j in children.get(name, []))
    return seen


# ------------------------------------------------------------------------------------------------ text output

def text_tree(robot):
    """The tree as indented lines: the root link, then '└─ joint [type] → child' per joint, nested."""
    lines, children, seen = [], robot.children(), set()

    def walk(name, indent):
        joints = children.get(name, [])
        for index, joint in enumerate(joints):
            last = index == len(joints) - 1
            line = indent + ("└─ " if last else "├─ ") + "%s [%s] → %s" % (joint.name, joint.type, joint.child)
            if joint.child in seen:
                lines.append(line + "  (cycle)")
                continue
            seen.add(joint.child)
            lines.append(line)
            walk(joint.child, indent + ("   " if last else "│  "))

    for root in robot.roots():
        seen.add(root)
        lines.append(root)
        walk(root, "")
    for name in robot.link_names:
        if name and name not in seen:
            lines.append("%s  (not connected to the root)" % name)
    return lines


# ------------------------------------------------------------------------------------------------ PDF output
#
# A tree drawing laid out like ROS urdf_to_graphviz: root at the top, every link a box, every joint a blue ellipse
# between its parent and child link, the joint origin (xyz, rpy) written next to the arrow into the joint.
# Written with the PDF base fonts (Helvetica), so no font or library is needed; text outside Latin-1 shows as "?".

# Helvetica advance widths (1/1000 em) of the printable ASCII characters; other characters count as 556.
_HELVETICA = dict(zip(
    " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~",
    [278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278] + [556] * 10 +
    [278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722,
     778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500,
     556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500,
     500, 500, 334, 260, 334, 584]))

NAME_SIZE, LABEL_SIZE, NODE_H, GAP, PAD = 10, 7.5, 24, 22, 36
LINE = LABEL_SIZE + 2.5
RED, ORANGE, BLACK, GREY, BLUE = (0.82, 0.16, 0.16), (0.85, 0.5, 0.0), (0, 0, 0), (0.45, 0.45, 0.45), (0, 0, 1)
MAX_PAGE = 14000.0  # PDF viewers accept pages up to 14400 pt; larger trees are scaled down


def text_width(text, size, bold=False):
    width = sum(_HELVETICA.get(c, 556) for c in text) * size / 1000.0
    return width * (1.12 if bold else 1.0)


def wrap(text, width, size):
    """Splits text into lines no wider than width (at spaces or path separators; long words are cut)."""
    lines, current = [], ""
    for token in re.findall(r"[^ \\/]*[ \\/]?", text):
        if not token:
            continue
        if current and text_width(current + token, size) > width:
            lines.append(current.rstrip())
            current = "    "
        while text_width(current + token, size) > width and len(token) > 1:
            cut = len(token)
            while cut > 1 and text_width(current + token[:cut], size) > width:
                cut -= 1
            lines.append(current + token[:cut])
            current, token = "    ", token[cut:]
        current += token
    if current.strip():
        lines.append(current.rstrip())
    return lines


def origin_label(joint):
    """The edge label of ROS urdf_to_graphviz: the joint origin, numbers as C++ streams print them (6 digits)."""
    origin = joint.element.find("origin")
    lines = []
    for attribute in ("xyz", "rpy"):
        text = origin.get(attribute, "0 0 0") if origin is not None else "0 0 0"
        values = numbers(text, 3)
        lines.append("%s: %s" % (attribute, " ".join("%g" % (v + 0.0) for v in values) if values else text))
    return lines


class _Node(object):
    """One box (link) or ellipse (joint) of the drawing.

    joint is the joint of the arrow that leads into this node (for a joint node: the joint itself); label the lines
    written next to that arrow (the origin, on the arrow into a joint node)."""

    def __init__(self, kind, name, joint, depth):
        self.kind, self.name, self.joint, self.depth, self.children = kind, name, joint, depth, []
        self.shape = "box" if kind == "link" else "ellipse"
        self.label = origin_label(joint) if kind == "joint" else []
        self.node_w = text_width(name, NAME_SIZE) + (16 if self.shape == "box" else 26)
        label_w = max(text_width(l, LABEL_SIZE) for l in self.label) if self.label else 0
        self.left = self.node_w / 2.0                        # extent of the subtree left of this node's centre
        self.right = max(self.node_w / 2.0, 6 + label_w)     # ... and right of it (the label sits on the right)
        self.x = 0.0


def tree_nodes(robot):
    """The drawing's nodes, link -> joint -> link: one tree per root, then links that cannot be reached from a root
    (each its own tree)."""
    children, seen = robot.children(), set()

    def build(name, joint, depth):
        seen.add(name)
        node = _Node("link", name, joint, depth)
        for j in children.get(name, []):
            if j.child in seen:
                continue
            joint_node = _Node("joint", j.name, j, depth + 1)
            joint_node.children.append(build(j.child, j, depth + 2))
            node.children.append(joint_node)
        return node

    trees = [build(root, None, 0) for root in robot.roots()]
    for name in robot.link_names:
        if name and name not in seen:
            parent_joints = robot.parent_joints().get(name, [])
            trees.append(build(name, parent_joints[0] if parent_joints else None, 0))
    return trees, seen


def _place(node):
    """Sets each child's x relative to its parent and the parent's left/right extents (tidy tree, top-down)."""
    if not node.children:
        return
    for child in node.children:
        _place(child)
    offset = 0.0
    for index, child in enumerate(node.children):
        if index:
            previous = node.children[index - 1]
            offset += previous.right + GAP + child.left
        child.x = offset
    shift = (node.children[0].x + node.children[-1].x) / 2.0
    for child in node.children:
        child.x -= shift
    node.left = max(node.left, max(child.left - child.x for child in node.children))
    node.right = max(node.right, max(child.right + child.x for child in node.children))


def _absolute(node, x, out):
    node.x = x
    out.append(node)
    for child in node.children:
        _absolute(child, x + child.x, out)


class _Canvas(object):
    """Collects PDF drawing operators in a top-left coordinate system (y grows downwards)."""

    def __init__(self, height):
        self.height, self.ops = height, []

    def y(self, value):
        return self.height - value

    def colour(self, rgb, stroke=True):
        self.ops.append("%.3f %.3f %.3f %s" % (rgb + ("RG" if stroke else "rg",)))

    def line(self, points, rgb=BLACK, width=0.8, dash=False):
        self.colour(rgb)
        self.ops.append("%.2f w %s" % (width, "[3 2] 0 d" if dash else "[] 0 d"))
        self.ops.append(" ".join("%.2f %.2f %s" % (x, self.y(y), "m" if i == 0 else "l")
                                 for i, (x, y) in enumerate(points)) + " S")

    def arrow_head(self, x, y, rgb=BLACK):
        self.colour(rgb, stroke=False)
        self.ops.append("%.2f %.2f m %.2f %.2f l %.2f %.2f l f" % (
            x, self.y(y), x - 3.2, self.y(y - 7), x + 3.2, self.y(y - 7)))

    def ellipse(self, cx, cy, rx, ry, rgb=BLACK, width=0.9, dash=False):
        k = 0.5523
        cy = self.y(cy)
        self.colour(rgb)
        self.ops.append("%.2f w %s" % (width, "[3 2] 0 d" if dash else "[] 0 d"))
        self.ops.append(
            "%.2f %.2f m %.2f %.2f %.2f %.2f %.2f %.2f c %.2f %.2f %.2f %.2f %.2f %.2f c "
            "%.2f %.2f %.2f %.2f %.2f %.2f c %.2f %.2f %.2f %.2f %.2f %.2f c S" % (
                cx + rx, cy,
                cx + rx, cy + k * ry, cx + k * rx, cy + ry, cx, cy + ry,
                cx - k * rx, cy + ry, cx - rx, cy + k * ry, cx - rx, cy,
                cx - rx, cy - k * ry, cx - k * rx, cy - ry, cx, cy - ry,
                cx + k * rx, cy - ry, cx + rx, cy - k * ry, cx + rx, cy))

    def rect(self, x, y, w, h, rgb=BLACK, width=0.9, dash=False):
        self.colour(rgb)
        self.ops.append("%.2f w %s" % (width, "[3 2] 0 d" if dash else "[] 0 d"))
        self.ops.append("%.2f %.2f %.2f %.2f re S" % (x, self.y(y + h), w, h))

    def text(self, x, y, value, size, bold=False, rgb=BLACK):
        self.colour(rgb, stroke=False)
        self.ops.append("BT /%s %.2f Tf %.2f %.2f Td (%s) Tj ET" % (
            "F2" if bold else "F1", size, x, self.y(y), _pdf_string(value)))


def _pdf_string(value):
    data = value.encode("latin-1", "replace").decode("latin-1")
    return data.replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)")


def write_pdf(robot, findings, path):
    """Writes the tree as a one-page PDF laid out like ROS urdf_to_graphviz: links as boxes, joints as blue ellipses,
    the joint origin on the arrow into each joint. Links or joints with an error are drawn red, with a warning orange,
    and the problems are listed under the tree."""
    trees, reached = tree_nodes(robot)
    for tree in trees:
        _place(tree)
    nodes, x = [], PAD
    for tree in trees:
        _absolute(tree, x + tree.left, nodes)
        x += tree.left + tree.right + GAP * 2
    tree_width = x - GAP * 2 + PAD

    depth_count = max([n.depth for n in nodes] + [0]) + 1
    label_lines = [max([len(n.label) for n in nodes if n.depth == d] + [0]) for d in range(depth_count)]
    header = 58
    rows, y = [], header
    for depth in range(depth_count):
        if depth:
            y += 10 + label_lines[depth] * LINE + 8
        rows.append(y)
        y += NODE_H
    tree_bottom = y + PAD

    level = {}
    for finding in findings:
        key = (finding.kind, finding.name)
        if level.get(key) != ERROR:
            level[key] = finding.level
    problems = sorted(findings, key=lambda f: (f.level != ERROR, f.kind, f.name))
    width = max(tree_width, text_width(robot.name or "?", 14, True) + PAD * 2, 600)
    problem_lines = []  # (finding, line); long messages are wrapped to the page width
    for finding in problems:
        for line in wrap("%s: %s: %s" % (finding.level, finding.target(), finding.message("en")),
                         width - PAD * 2, LABEL_SIZE + 0.5):
            problem_lines.append((finding, line))
    height = tree_bottom + (len(problem_lines) * (LINE + 1) + 24 if problem_lines else 0)

    canvas = _Canvas(height)
    errors = sum(1 for f in findings if f.level == ERROR)
    warnings = sum(1 for f in findings if f.level == WARNING)
    canvas.text(PAD, 28, robot.name or "?", 14, bold=True)
    canvas.text(PAD, 44, "%s  -  %d links, %d joints, %d errors, %d warnings" % (
        os.path.basename(robot.path), len(robot.links), len(robot.joints), errors, warnings), 8.5, rgb=GREY)

    def state_colour(kind, name, default=BLACK):
        state = level.get((kind, name))
        return RED if state == ERROR else ORANGE if state == WARNING else default

    for node in nodes:
        top = rows[node.depth]
        for child in node.children:
            ctop = rows[child.depth]
            bus = top + NODE_H + 8
            rgb = state_colour("joint", child.joint.name) if child.joint is not None else BLACK
            canvas.line([(node.x, top + NODE_H), (node.x, bus), (child.x, bus), (child.x, ctop - 1)], rgb,
                        width=1.6 if rgb != BLACK else 0.8)
            canvas.arrow_head(child.x, ctop, rgb)
            for index, line in enumerate(child.label):
                canvas.text(child.x + 6, bus + 4 + (index + 1) * LINE - 2, line, LABEL_SIZE, rgb=rgb)
        detached_node = node.depth == 0 and node.name not in robot.roots()
        default = BLUE if node.kind == "joint" else BLACK
        rgb = state_colour(node.kind, node.name, default)
        thick = 1.8 if rgb not in (BLACK, BLUE) else 0.9
        if node.shape == "box":
            canvas.rect(node.x - node.node_w / 2.0, top, node.node_w, NODE_H, rgb, width=thick, dash=detached_node)
        else:
            canvas.ellipse(node.x, top + NODE_H / 2.0, node.node_w / 2.0, NODE_H / 2.0, rgb, width=thick,
                           dash=detached_node)
        canvas.text(node.x - text_width(node.name, NAME_SIZE) / 2.0, top + NODE_H / 2.0 + 3.6, node.name,
                    NAME_SIZE, rgb=rgb)
        if detached_node and node.joint is not None:
            canvas.text(node.x + 6, top - 4, "(parent link \"%s\" missing)" % node.joint.parent, LABEL_SIZE,
                        rgb=RED)

    y = tree_bottom
    for finding, line in problem_lines:
        y += LINE + 1
        canvas.text(PAD, y, line, LABEL_SIZE + 0.5, rgb=RED if finding.level == ERROR else ORANGE)

    scale = min(1.0, MAX_PAGE / width, MAX_PAGE / height)
    content = "%.5f 0 0 %.5f 0 0 cm\n%s" % (scale, scale, "\n".join(canvas.ops))
    _write_pdf_file(path, width * scale, height * scale, content, robot.name or "URDF tree")


def _write_pdf_file(path, width, height, content, title):
    stream = content.encode("latin-1")
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        ("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 %.2f %.2f] /Contents 4 0 R "
         "/Resources << /Font << /F1 5 0 R /F2 6 0 R >> >> >>" % (width, height)).encode("ascii"),
        b"<< /Length %d >>\nstream\n" % len(stream) + stream + b"\nendstream",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
        ("<< /Title (%s) /Producer (SW2URDF urdf_tree) >>" % _pdf_string(title)).encode("latin-1"),
    ]
    out = bytearray(b"%PDF-1.4\n%\xe2\xe3\xcf\xd3\n")
    offsets = []
    for number_, body in enumerate(objects, 1):
        offsets.append(len(out))
        out += b"%d 0 obj\n" % number_ + body + b"\nendobj\n"
    xref = len(out)
    out += b"xref\n0 %d\n0000000000 65535 f \n" % (len(objects) + 1)
    for offset in offsets:
        out += b"%010d 00000 n \n" % offset
    out += b"trailer\n<< /Size %d /Root 1 0 R /Info %d 0 R >>\nstartxref\n%d\n%%%%EOF\n" % (
        len(objects) + 1, len(objects), xref)
    with open(path, "wb") as handle:
        handle.write(bytes(out))


# ------------------------------------------------------------------------------------------------ main

def report(path, args, out):
    try:
        robot_element = load(path)
    except (OSError, ValueError) as error:
        out.write("%s\n  error: %s\n" % (path, MESSAGES[args.lang]["read_error"].format(detail=error)))
        return EXIT_ERROR
    if robot_element.tag != "robot":
        out.write("%s\n  error: %s\n" % (path, MESSAGES[args.lang]["not_robot"].format(tag=robot_element.tag)))
        return EXIT_ERROR
    robot = Robot(robot_element, path)
    findings = check(robot, check_meshes=not args.no_meshes)
    errors = [f for f in findings if f.level == ERROR]
    warnings = [f for f in findings if f.level == WARNING]
    out.write("%s: robot \"%s\", %d links, %d joints, %d errors, %d warnings\n" % (
        path, robot.name, len(robot.links), len(robot.joints), len(errors), len(warnings)))
    if args.text:
        for line in text_tree(robot):
            out.write("  " + line + "\n")
    for finding in errors + (warnings if not args.quiet else []):
        out.write("  %s: %s: %s\n" % (finding.level, finding.target(), finding.message(args.lang)))
    if args.pdf:
        target = args.pdf
        if len(args.files) > 1 or args.examples:
            os.makedirs(target, exist_ok=True)
            stem = os.path.splitext(os.path.basename(path))[0]
            target = os.path.join(args.pdf, stem + "_tree.pdf")
            index = 2
            while target in args.written:  # two inputs with the same file name
                target = os.path.join(args.pdf, "%s_%d_tree.pdf" % (stem, index))
                index += 1
        args.written.add(target)
        write_pdf(robot, findings, target)
        out.write("  wrote %s\n" % target)
    return EXIT_ERROR if errors else EXIT_OK


def main(argv=None, out=sys.stdout):
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("files", nargs="*", help=".urdf or .xacro files")
    parser.add_argument("--examples", action="store_true", help="check every committed examples/**/urdf/*.urdf")
    parser.add_argument("--pdf", metavar="PATH",
                        help="draw the tree as a PDF (a folder when there is more than one file)")
    parser.add_argument("--text", action="store_true", help="print the tree as text")
    parser.add_argument("--quiet", action="store_true", help="print errors only, no warnings")
    parser.add_argument("--no-meshes", action="store_true", help="do not check that mesh files exist")
    parser.add_argument("--lang", choices=sorted(MESSAGES), default="en", help="language of the console messages (the PDF is in English)")
    args = parser.parse_args(argv)
    args.written = set()
    files = list(args.files)
    if args.examples:
        files += sorted(glob.glob(os.path.join(REPO, "examples", "**", "urdf", "*.urdf"), recursive=True))
    if not files:
        parser.error("give at least one file, or --examples")
    result = EXIT_OK
    for path in files:
        result = max(result, report(path, args, out))
    return result


if __name__ == "__main__":
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
