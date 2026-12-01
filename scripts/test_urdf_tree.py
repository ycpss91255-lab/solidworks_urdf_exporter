#!/usr/bin/env python3
"""Tests for scripts/urdf_tree.py. Standard library only: python scripts/test_urdf_tree.py"""
import io
import os
import re
import shutil
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import urdf_tree  # noqa: E402

INERTIAL = ('<inertial><origin xyz="0 0 0" rpy="0 0 0"/><mass value="1"/>'
            '<inertia ixx="1" ixy="0" ixz="0" iyy="1" iyz="0" izz="1"/></inertial>')


def link(name, inertial=INERTIAL, extra=""):
    return '<link name="%s">%s%s</link>' % (name, inertial, extra)


def joint(name, parent, child, kind="revolute", body=None):
    if body is None:
        body = '<axis xyz="0 0 1"/><limit lower="-1" upper="1" effort="10" velocity="1"/>'
    return ('<joint name="%s" type="%s"><origin xyz="0 0 0" rpy="0 0 0"/>'
            '<parent link="%s"/><child link="%s"/>%s</joint>' % (name, kind, parent, child, body))


def robot(*parts):
    return urdf_tree.Robot(ET.fromstring('<robot name="r">%s</robot>' % "".join(parts)), "r.urdf")


def codes(findings, level=None):
    return sorted(f.code for f in findings if level is None or f.level == level)


class Checks(unittest.TestCase):
    def check(self, *parts):
        return urdf_tree.check(robot(*parts), check_meshes=False)

    def test_valid_chain_has_no_findings(self):
        self.assertEqual([], self.check(link("a"), link("b"), link("c"),
                                        joint("j1", "a", "b"), joint("j2", "b", "c", "prismatic")))

    def test_duplicate_names(self):
        found = self.check(link("a"), link("b"), link("b"), joint("j", "a", "b"), joint("j", "a", "b"))
        self.assertIn("duplicate_link", codes(found))
        self.assertIn("duplicate_joint", codes(found))

    def test_empty_name(self):
        self.assertIn("empty_name", codes(self.check(link("a"), link(""))))

    def test_unknown_type(self):
        self.assertIn("unknown_type", codes(self.check(link("a"), link("b"), joint("j", "a", "b", "hinge"))))

    def test_missing_link_and_detached_child_is_not_a_cycle(self):
        found = self.check(link("a"), link("b"), link("c"), joint("j1", "a", "b"), joint("j2", "x", "c"))
        self.assertEqual(["missing_link"], codes(found))
        self.assertEqual("parent", found[0].values["role"])

    def test_missing_parent_and_child_tags(self):
        found = self.check(link("a"), '<joint name="j" type="fixed"/>')
        self.assertIn("missing_parent_tag", codes(found))
        self.assertIn("missing_child_tag", codes(found))

    def test_self_joint(self):
        self.assertIn("self_joint", codes(self.check(link("a"), joint("j", "a", "a", "fixed", ""))))

    def test_two_parents(self):
        found = self.check(link("a"), link("b"), link("c"), joint("j1", "a", "c"), joint("j2", "b", "c"),
                           joint("j3", "a", "b"))
        self.assertIn("two_parents", codes(found))

    def test_many_roots(self):
        self.assertIn("many_roots", codes(self.check(link("a"), link("b"))))

    def test_no_root(self):
        found = self.check(link("a"), link("b"), joint("j1", "a", "b"), joint("j2", "b", "a"))
        self.assertIn("no_root", codes(found))

    def test_cycle_below_root(self):
        found = self.check(link("r"), link("a"), link("b"), joint("j0", "r", "x"),
                           joint("j1", "a", "b"), joint("j2", "b", "a"))
        self.assertIn("cycle", codes(found))

    def test_bad_origin(self):
        body = '<axis xyz="0 0 1"/><limit lower="0" upper="1" effort="1" velocity="1"/>'
        text = joint("j", "a", "b", "revolute", body).replace('xyz="0 0 0"', 'xyz="0 0"', 1)
        self.assertIn("bad_number", codes(self.check(link("a"), link("b"), text)))

    def test_axis(self):
        limit = '<limit lower="0" upper="1" effort="1" velocity="1"/>'
        self.assertIn("zero_axis", codes(self.check(
            link("a"), link("b"), joint("j", "a", "b", "revolute", '<axis xyz="0 0 0"/>' + limit))))
        self.assertIn("axis_not_unit", codes(self.check(
            link("a"), link("b"), joint("j", "a", "b", "revolute", '<axis xyz="0 0 2"/>' + limit))))
        self.assertIn("default_axis", codes(self.check(
            link("a"), link("b"), joint("j", "a", "b", "revolute", limit))))
        self.assertEqual([], self.check(link("a"), link("b"), joint("j", "a", "b", "fixed", "")))

    def test_limits(self):
        axis = '<axis xyz="1 0 0"/>'
        cases = {
            axis: "missing_limit",
            axis + '<limit lower="1" upper="0" effort="1" velocity="1"/>': "limit_order",
            axis + '<limit lower="0" upper="0" effort="1" velocity="1"/>': "limit_zero_range",
            axis + '<limit lower="0" upper="1" velocity="1"/>': "limit_attr",
            axis + '<limit lower="0" upper="1" effort="0" velocity="1"/>': "limit_zero",
            axis + '<limit lower="a" upper="1" effort="1" velocity="1"/>': "bad_number",
        }
        for body, code in cases.items():
            for kind in ("revolute", "prismatic"):
                found = self.check(link("a"), link("b"), joint("j", "a", "b", kind, body))
                self.assertIn(code, codes(found), (kind, body))
        # continuous joints need no limit
        self.assertEqual([], self.check(link("a"), link("b"), joint("j", "a", "b", "continuous", axis)))

    def test_mimic(self):
        body = '<axis xyz="0 0 1"/><limit lower="0" upper="1" effort="1" velocity="1"/><mimic joint="%s"/>'
        self.assertIn("mimic_missing", codes(self.check(
            link("a"), link("b"), joint("j", "a", "b", "revolute", body % "nope"))))
        self.assertEqual([], self.check(link("a"), link("b"), link("c"), joint("j", "a", "b"),
                                        joint("k", "a", "c", "revolute", body % "j")))

    def test_inertial(self):
        geometry = '<visual><geometry><box size="1 1 1"/></geometry></visual>'
        self.assertEqual([], self.check(link("frame", inertial="")))
        self.assertIn("no_inertial", codes(self.check(link("a", inertial="", extra=geometry))))
        self.assertIn("bad_mass", codes(self.check(link("a", INERTIAL.replace('value="1"', 'value="0"')))))
        self.assertIn("no_mass", codes(self.check(link("a", INERTIAL.replace('<mass value="1"/>', "")))))
        self.assertIn("inertia_missing", codes(self.check(link("a", re.sub("<inertia .*?/>", "", INERTIAL)))))
        self.assertIn("inertia_not_pd", codes(self.check(link("a", INERTIAL.replace('izz="1"', 'izz="-1"')))))
        self.assertIn("inertia_triangle", codes(self.check(link("a", INERTIAL.replace('izz="1"', 'izz="3"')))))

    def test_principal_moments(self):
        moments = urdf_tree.principal_moments([[2, 1, 0], [1, 2, 0], [0, 0, 5]])
        for got, want in zip(moments, [1, 3, 5]):
            self.assertAlmostEqual(got, want)


class Meshes(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp()
        os.makedirs(os.path.join(self.root, "pkg", "urdf"))
        os.makedirs(os.path.join(self.root, "pkg", "meshes"))
        open(os.path.join(self.root, "pkg", "meshes", "a.STL"), "w").close()
        self.urdf = os.path.join(self.root, "pkg", "urdf", "r.urdf")

    def tearDown(self):
        shutil.rmtree(self.root)

    def findings(self, filename):
        mesh = '<visual><geometry><mesh filename="%s"/></geometry></visual>' % filename
        collision = mesh.replace("visual", "collision")
        element = ET.fromstring('<robot name="r">%s</robot>' % link("a", extra=mesh + collision))
        return urdf_tree.check(urdf_tree.Robot(element, self.urdf))

    def test_package_mesh_found(self):
        self.assertEqual([], self.findings("package://pkg/meshes/a.STL"))

    def test_relative_mesh_found(self):
        self.assertEqual([], self.findings("../meshes/a.STL"))

    def test_missing_mesh_reported_once(self):
        found = self.findings("package://pkg/meshes/b.STL")
        self.assertEqual(["mesh_missing"], codes(found))
        self.assertEqual("visual/collision", found[0].values["part"])

    def test_unknown_package(self):
        self.assertEqual(["mesh_unresolved"], codes(self.findings("package://other/meshes/a.STL")))


class Output(unittest.TestCase):
    def test_text_tree(self):
        lines = urdf_tree.text_tree(robot(link("a"), link("b"), link("c"), link("d"),
                                          joint("j1", "a", "b"), joint("j2", "a", "c"), joint("j3", "x", "d")))
        self.assertEqual(["a", "├─ j1 [revolute] → b", "└─ j2 [revolute] → c",
                          "d  (not connected to the root)"], lines)

    def test_tree_layout_children_do_not_overlap(self):
        r = robot(link("root"), *[link("child_%d" % i) for i in range(5)] +
                  [joint("joint_%d" % i, "root", "child_%d" % i, "fixed", "") for i in range(5)])
        trees, _ = urdf_tree.tree_nodes(r)
        urdf_tree._place(trees[0])
        children = trees[0].children
        for a, b in zip(children, children[1:]):
            self.assertGreaterEqual(b.x - b.left, a.x + a.right + urdf_tree.GAP - 1e-6)
        self.assertAlmostEqual(0.0, (children[0].x + children[-1].x) / 2.0)

    def test_wrap(self):
        lines = urdf_tree.wrap("error: link a: mesh not found (looked at C:\\a\\b\\c\\d\\e.STL)", 120, 8)
        self.assertGreater(len(lines), 1)
        for line in lines:
            self.assertLessEqual(urdf_tree.text_width(line, 8), 120)
        self.assertEqual("error: link a: mesh not found (looked at C:\\a\\b\\c\\d\\e.STL)",
                         "".join(l.strip() if i else l for i, l in enumerate(lines)).replace("found(", "found ("))

    def pdf(self, r, findings):
        folder = tempfile.mkdtemp()
        try:
            path = os.path.join(folder, "t.pdf")
            urdf_tree.write_pdf(r, findings, path)
            with open(path, "rb") as handle:
                return handle.read()
        finally:
            shutil.rmtree(folder)

    def test_pdf_is_well_formed(self):
        data = self.pdf(robot(link("a"), link("b"), joint("j", "a", "b")), [])
        self.assertTrue(data.startswith(b"%PDF-1.4"))
        self.assertTrue(data.rstrip().endswith(b"%%EOF"))
        xref = int(re.search(rb"startxref\n(\d+)", data).group(1))
        self.assertTrue(data[xref:].startswith(b"xref"))
        offsets = [int(o) for o in re.findall(rb"(\d{10}) 00000 n", data)]
        for number_, offset in enumerate(offsets, 1):
            self.assertTrue(data[offset:].startswith(b"%d 0 obj" % number_), number_)
        stream = re.search(rb"<< /Length (\d+) >>\nstream\n", data)
        length = int(stream.group(1))
        self.assertEqual(b"\nendstream", data[stream.end() + length:stream.end() + length + 10])

    def test_origin_label(self):
        r = robot(link("a"), link("b"), joint("j", "a", "b").replace('xyz="0 0 0"', 'xyz="0.0219998 0 -0.005"', 1))
        self.assertEqual(["xyz: 0.0219998 0 -0.005", "rpy: 0 0 0"], urdf_tree.origin_label(r.joints[0]))

    def test_tree_is_link_joint_link(self):
        r = robot(link("a"), link("b"), joint("j", "a", "b"))
        trees, _ = urdf_tree.tree_nodes(r)
        joint_node = trees[0].children[0]
        child = joint_node.children[0]
        self.assertEqual([("link", "box", "a"), ("joint", "ellipse", "j"), ("link", "box", "b")],
                         [(n.kind, n.shape, n.name) for n in (trees[0], joint_node, child)])
        self.assertEqual(["xyz: 0 0 0", "rpy: 0 0 0"], joint_node.label)
        self.assertEqual([], child.label)
        self.assertEqual([0, 1, 2], [trees[0].depth, joint_node.depth, child.depth])

    def test_pdf_draws_boxes_blue_joints_and_origins(self):
        r = robot(link("a"), link("b"), joint("j", "a", "b").replace('xyz="0 0 0"', 'xyz="0.0219998 0 -0.005"', 1))
        data = self.pdf(r, [])
        self.assertIn(b"re S", data)                   # link boxes
        self.assertIn(b"0.000 0.000 1.000 RG", data)   # blue joint ellipses
        for text in (b"(a) Tj", b"(b) Tj", b"(j) Tj", b"(xyz: 0.0219998 0 -0.005) Tj", b"(rpy: 0 0 0) Tj"):
            self.assertIn(text, data)
        self.assertNotIn(b"0.820 0.160 0.160", data)

    def test_pdf_marks_errors_red_and_lists_them(self):
        r = robot(link("a"), link("b"), joint("j", "a", "b", "prismatic", '<axis xyz="0 0 0"/>'
                                              '<limit lower="0" upper="1" effort="1" velocity="1"/>'))
        data = self.pdf(r, urdf_tree.check(r, check_meshes=False))
        self.assertIn(b"0.820 0.160 0.160 RG", data)
        self.assertIn(b"(error: joint j: axis is zero) Tj", data)

    def test_pdf_escapes_text(self):
        data = self.pdf(robot(link("a(1)\\")), [])
        self.assertIn(b"(a\\(1\\)\\\\) Tj", data)

    def test_pdf_page_is_limited(self):
        r = robot(link("root"), *[link("child_with_a_long_name_%d" % i) for i in range(120)] +
                  [joint("joint_%d" % i, "root", "child_with_a_long_name_%d" % i, "fixed", "") for i in range(120)])
        data = self.pdf(r, [])
        width, height = [float(v) for v in re.search(rb"/MediaBox \[0 0 ([\d.]+) ([\d.]+)\]", data).groups()]
        self.assertLessEqual(width, 14400)
        self.assertLessEqual(height, 14400)

    def test_languages_have_the_same_messages(self):
        self.assertEqual(set(urdf_tree.MESSAGES["en"]), set(urdf_tree.MESSAGES["zh-TW"]))
        for lang, table in urdf_tree.MESSAGES.items():
            for key, text in table.items():
                fields = set(re.findall(r"{(\w+)", text))
                other = set(re.findall(r"{(\w+)", urdf_tree.MESSAGES["en"][key]))
                self.assertEqual(other, fields, (lang, key))


class CommandLine(unittest.TestCase):
    def run_main(self, argv):
        out = io.StringIO()
        return urdf_tree.main(argv, out), out.getvalue()

    def test_examples_have_no_errors(self):
        code, text = self.run_main(["--examples", "--quiet"])
        self.assertEqual(urdf_tree.EXIT_OK, code, text)
        self.assertGreaterEqual(text.count(" 0 errors"), 9)

    def test_error_exit_code_and_unreadable_file(self):
        folder = tempfile.mkdtemp()
        try:
            bad = os.path.join(folder, "bad.urdf")
            with open(bad, "w") as handle:
                handle.write('<robot name="r"><link name="a"/><link name="b"/></robot>')
            self.assertEqual(urdf_tree.EXIT_ERROR, self.run_main([bad])[0])
            self.assertEqual(urdf_tree.EXIT_ERROR, self.run_main([os.path.join(folder, "none.urdf")])[0])
            notrobot = os.path.join(folder, "x.urdf")
            with open(notrobot, "w") as handle:
                handle.write("<sdf/>")
            self.assertEqual(urdf_tree.EXIT_ERROR, self.run_main([notrobot])[0])
        finally:
            shutil.rmtree(folder)

    def test_pdf_folder_for_many_files(self):
        folder = tempfile.mkdtemp()
        try:
            code, _ = self.run_main(["--examples", "--quiet", "--pdf", folder])
            self.assertEqual(urdf_tree.EXIT_OK, code)
            self.assertGreaterEqual(len([f for f in os.listdir(folder) if f.endswith("_tree.pdf")]), 9)
        finally:
            shutil.rmtree(folder)

    def test_pdf_files_with_the_same_name_do_not_overwrite(self):
        folder = tempfile.mkdtemp()
        try:
            for sub in ("one", "two"):
                os.makedirs(os.path.join(folder, sub))
                with open(os.path.join(folder, sub, "r.urdf"), "w") as handle:
                    handle.write('<robot name="%s"><link name="a"/></robot>' % sub)
            out = os.path.join(folder, "out")
            code, _ = self.run_main([os.path.join(folder, "one", "r.urdf"), os.path.join(folder, "two", "r.urdf"),
                                     "--pdf", out])
            self.assertEqual(urdf_tree.EXIT_OK, code)
            self.assertEqual(["r_2_tree.pdf", "r_tree.pdf"], sorted(os.listdir(out)))
        finally:
            shutil.rmtree(folder)


class AddinReference(unittest.TestCase):
    """The add-in's C# port (SW2URDF/Test/TestUrdfTree.cs) is compared with this script through a reference file."""

    def test_reference_is_current(self):
        import make_urdf_tree_reference
        out = io.StringIO()
        stdout, sys.stdout = sys.stdout, out
        try:
            code = make_urdf_tree_reference.main(["--check"])
        finally:
            sys.stdout = stdout
        self.assertEqual(0, code, out.getvalue())

if __name__ == "__main__":
    unittest.main()
