#!/usr/bin/env python3
"""Writes the reference that the add-in's C# port of urdf_tree.py is tested against (issue 299).

For every committed examples/**/urdf/*.urdf and every crafted case in SW2URDF/Test/UrdfTree/*.urdf it records what
scripts/urdf_tree.py finds and draws: the findings (level, target, code, message), the drawing's nodes in drawing order
(depth, kind, name, x, the origin label on the arrow into the node) and the SHA-256 of the PDF. The C# test
SW2URDF/Test/TestUrdfTree.cs runs the port on the same files and compares every line.

The repository path inside a message (a missing mesh) is written as <repo>; the PDF of such a case depends on where
the repository is checked out, so its hash is written as "-" and only the findings and the layout are compared.

  python scripts/make_urdf_tree_reference.py           # rewrite SW2URDF/Test/UrdfTree/reference.tsv
  python scripts/make_urdf_tree_reference.py --check   # exit 1 when the file is not current
Standard library only.
"""
import argparse
import glob
import hashlib
import os
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import urdf_tree  # noqa: E402

CASES = os.path.join(REPO, "SW2URDF", "Test", "UrdfTree")
REFERENCE = os.path.join(CASES, "reference.tsv")


def inputs():
    found = glob.glob(os.path.join(REPO, "examples", "**", "urdf", "*.urdf"), recursive=True)
    found += glob.glob(os.path.join(CASES, "*.urdf"))
    return sorted(os.path.relpath(p, REPO).replace(os.sep, "/") for p in found)


def hide_repo(text):
    """The text with the repository path written as <repo> and \\ as /."""
    for root in (REPO, os.path.normpath(REPO)):
        text = text.replace(root, "<repo>")
    return text.replace("\\", "/")


def nodes(robot):
    trees, _ = urdf_tree.tree_nodes(robot)
    for tree in trees:
        urdf_tree._place(tree)
    result, x = [], urdf_tree.PAD
    for tree in trees:
        urdf_tree._absolute(tree, x + tree.left, result)
        x += tree.left + tree.right + urdf_tree.GAP * 2
    return result


def lines():
    out = []
    folder = tempfile.mkdtemp()
    try:
        for relative in inputs():
            path = os.path.join(REPO, *relative.split("/"))
            robot = urdf_tree.Robot(urdf_tree.load(path), path)
            findings = urdf_tree.check(robot)
            out.append("case\t%s" % relative)
            hidden = False
            for f in findings:
                message = hide_repo(f.message("en"))
                hidden = hidden or message != f.message("en")
                out.append("finding\t%s\t%s\t%s\t%s\t%s" % (f.level, f.kind, f.name, f.code, message))
            for node in nodes(robot):
                out.append("node\t%d\t%s\t%s\t%.2f\t%s" % (node.depth, node.kind, node.name, node.x, " | ".join(node.label)))
            pdf = os.path.join(folder, "tree.pdf")
            urdf_tree.write_pdf(robot, findings, pdf)
            with open(pdf, "rb") as handle:
                digest = hashlib.sha256(handle.read()).hexdigest()
            out.append("pdf\t%s" % ("-" if hidden else digest))
    finally:
        shutil.rmtree(folder)
    return out


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("--check", action="store_true", help="exit 1 when the reference file is not current")
    args = parser.parse_args(argv)
    text = "\n".join(lines()) + "\n"
    if args.check:
        with open(REFERENCE, encoding="utf-8", newline="") as handle:
            current = handle.read()
        if current.replace("\r\n", "\n") != text:
            print("%s is not current: run python scripts/make_urdf_tree_reference.py" % REFERENCE)
            return 1
        print("%s is current" % REFERENCE)
        return 0
    with open(REFERENCE, "w", encoding="utf-8", newline="") as handle:
        handle.write(text)
    print("wrote %s" % REFERENCE)
    return 0


if __name__ == "__main__":
    sys.exit(main())
