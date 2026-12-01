# Testing SW2URDF

The tests are xUnit tests in `SW2URDF/Test/`. Some need SolidWorks, some do not. See
`TestRunner/README.md` for building and starting the runner.

## SolidWorks installation folder

`SW2URDF.csproj` and `TestRunner.csproj` take the SolidWorks interop DLLs from the property `SolidWorksDir`.
Its default is `SOLIDWORKS Corp\SOLIDWORKS` under the 64-bit Program Files folder (`%ProgramW6432%`,
normally `C:\Program Files`). When SolidWorks is installed elsewhere, set the folder that holds
`SLDWORKS.exe` and `SolidWorks.Interop.sldworks.dll`, either for one build:

    msbuild SW2URDF\SW2URDF.csproj /p:SolidWorksDir="D:\SOLIDWORKS Corp\SOLIDWORKS"

or for every build and script, as an environment variable (MSBuild reads environment variables as
properties):

    set SolidWorksDir=D:\SOLIDWORKS Corp\SOLIDWORKS

`scripts/test_configuration_live.py` uses the same variable, or `--solidworks-dir <folder>`, to find the
interop DLLs it compiles its probe against.

## Choosing the SolidWorks instance

`SWTestFixture` starts SolidWorks through the generic `SldWorks.Application` ProgID by default, which lets
Windows pick any instance. To bind the tests to one process instead, set the process id before running:

    set SW2URDF_TEST_PID=12345
    TestRunner.exe TestExportHelper

The fixture then looks up `SolidWorks_PID_12345` in the Running Object Table, checks that
`ISldWorks.GetProcessID` agrees, and uses only that instance. If it is not running, or is registered with
another process id, the tests fail with a clear message; they never fall back to another instance. Without
the variable the previous behaviour is unchanged (issue #16).

The SolidWorks tests open and close documents, so use an instance that holds nothing you need.

`SW2URDF_EXAMPLES_DIR` (optional) points the tests at an `examples` folder when the test DLL is not in the
usual `SW2URDF\bin\...` folder inside the repository, for example after a build into another output folder.

## Tests that do not need SolidWorks

`TestSolidWorksBinding` (the variable above) and `TestTwoBoxesFixture` (the example below exists and stays
small) never start or connect to SolidWorks. Parameterless `[Fact]` tests like these can be run from a
built DLL without a runner:

    powershell -File scripts\test_logic.ps1 -AssemblyPath <path to SW2URDF.dll> [-Filter <class name part>]

(`[Theory]` cases need the xUnit runner.)

## The TWO_BOXES example

`examples/TWO_BOXES` is a minimal, abstract model for tests of configuration handling and mesh export
(about 0.2 MB in total):

| File | Content |
|------|---------|
| `BOX_RED.SLDPRT` | 50 mm cube, red, configuration `Default` |
| `BOX_BLUE.SLDPRT` | 25 mm square, blue, configurations `Short` (20 mm high) and `Tall` (60 mm high) |
| `TWO_BOXES.SLDASM` | both parts at 0 and 100 mm along X; configuration `CFG_BOTH` has both boxes (the blue one in `Tall`), `CFG_RED_ONLY` suppresses the blue box |

The model carries no URDF export data. Tests that need a link tree build one in code. Tests that export or
save should work on a temporary copy, not on the files in `examples`.

Names and expectations are in `SW2URDF/Test/TwoBoxesModel.cs`.

### Regenerating it

`scripts/make_test_fixtures.py` (pywin32) rebuilds the three files. It binds to the SolidWorks process you
name through its Running Object Table entry, and never starts or closes SolidWorks:

    python scripts\make_test_fixtures.py --pid 12345 [--output <folder>]

It replaces existing files of the same names in the output folder (default `examples/TWO_BOXES`) and needs
the default part and assembly templates configured in that SolidWorks. Keep `TwoBoxesModel.cs` in sync when
changing it.

## Testing configurations (SolidWorks configuration x URDF export configuration)

The exporter keeps its link/joint settings **per SolidWorks configuration**. Three ways to test that, from
cheapest to most thorough: SolidWorks-free unit tests, a live script that does everything by itself, and a
manual checklist for the user interface.

### What is stored where

| Item | Where | Behaviour |
|------|-------|-----------|
| Settings of one SolidWorks configuration (created when the exporter opens with that configuration active, not for all configurations at once) | one SolidWorks attribute per configuration, named exactly like the configuration (definition `URDF Export Configuration Data`) | written when you save while that configuration is active; read first |
| Grouping | feature tree folder `URDF Export Configuration` holding those attributes | appearance only; created on the first save, rebuilt when attributes are added |
| Legacy shared settings | attribute `URDF Export Configuration (v1.4)` (older: `(v1.3)`, `URDF Export Configuration`) | read only as a fallback when the active configuration has no attribute of its own; never changed by a save, never renamed |

The same applies to assemblies and parts (the part exporter stores the inertial, visual and collision values
this way). Details and versioning rules: `CONFIGURATION_FORMAT.md`.
Renaming a SolidWorks configuration does not rename its attribute. When the exporter opens with the renamed
configuration active, and it has no settings of its own, it asks whether to use the settings of the old name.
*Yes* moves them to the new name (the old entry stays, empty). *No* changes nothing: the legacy fallback
applies, else "new settings", the old attribute is reported in the log as an orphan, and the question comes
again until the new name has settings (a copy of the legacy ones counts). The log is `sw2urdf_logs\sw2urdf.log` in your user folder.

### 1. Unit tests (no SolidWorks needed)

Processes that run at the same time do not share a log: the first one has `sw2urdf_logs\sw2urdf.log`, the next
one `sw2urdf-2.log` and so on.

`TestConfigurationFormat` (format versions and fallback order) and `TestConfigurationStatus` (texts of the
configuration indicator) run with `scripts\test_logic.ps1 -AssemblyPath <path to SW2URDF.dll> -Filter Configuration`.
The `TestPerConfiguration` and `TestPartPerConfiguration` classes cover the same behaviour with the real
SolidWorks API through the xUnit runner (see "Choosing the SolidWorks instance").

### 2. Automated live check: `scripts/test_configuration_live.py`

It starts a SolidWorks instance of its own (or uses one you own), builds the small two-configuration scratch
models in a temporary folder, runs `scripts/ConfigurationLiveProbe.cs` against a built `SW2URDF.dll` and prints
`PASS`/`FAIL` for each check. It closes the instance it started and deletes the temporary folder; it never
touches other SolidWorks instances or real documents.

Build a private copy of the exporter without registering it, then run the script:

    powershell -File scripts\test_build.ps1 -OutputDirectory <build folder>
    python scripts\test_configuration_live.py --dll <build folder> --launcher <path to your guarded launch script>

* `--launcher` (or environment variable `SW2URDF_SW_LAUNCHER`) is a script that starts a new SolidWorks and
  writes `{"pid": ...}` to the file given with `--output` (the arguments `--launch --session-file <file>
  --output <file>` are passed). Alternatively pass `--pid <pid>` of an instance you own that holds no documents;
  that instance is left running.
* `--sign <certificate thumbprint>` signs the compiled probe with a certificate from the current user's
  store, for environments that only run signed code. Sign `SW2URDF.dll` yourself in that case.
* `--keep` keeps the temporary folder. Needs pywin32 and the .NET Framework 4 compiler (`csc.exe`).
* Exit code 0 when every check passes. The checks, grouped:
  * assembly, `CFG_BOTH` / `CFG_RED_ONLY`: different link names per configuration, independent after switching
    back, the indicator source (`New` / `Configuration` / `Shared`), one attribute per configuration and the
    feature tree folder, survival of save, close and reopen;
  * legacy: a model with only the shared attribute loads it in every configuration; saving one configuration
    changes only that one;
  * non-ASCII: a Chinese/accented/Greek link name and a configuration with a non-ASCII name round trip,
    also through save and reopen;
  * rename: the old attribute is detected as orphan, loading is not blocked;
  * part, `Short` / `Tall`: independent values, legacy fallback, non-ASCII text (the part exporter does not
    store the link name, so the visual material name is used).

### 3. Manual checklist in SolidWorks

Use copies of `examples/TWO_BOXES` (never the files in the repository). Open the add-in from
`Tools > Export as URDF`. The exporter shows a status line with the active configuration and where its settings
come from: *"Configuration: X. Settings saved for this configuration."*, *"... loaded from the shared (legacy)
data; they are saved to this configuration on the next save."* or *"... New settings: nothing is saved ..."*.
(The language follows the SolidWorks language; with zh-TW the line is Chinese.)

**Assembly** (`TWO_BOXES.SLDASM`):

1. Activate `CFG_BOTH` in the ConfigurationManager. Open the exporter. Expect the status line to say
   *new settings* for `CFG_BOTH`. Build a link (the base link containing both boxes), name it `link_both`,
   save/close the exporter.
1. Activate `CFG_RED_ONLY`. Open the exporter. Expect *new settings* and an empty tree: the other
   configuration's link must not appear. Name the link `link_red` (red box only), save and close.
1. Activate `CFG_BOTH` again, open the exporter. Expect `link_both` and *Settings saved for this
   configuration*. Repeat for `CFG_RED_ONLY`: expect `link_red`. This is the independence check.
1. In the feature tree expand `URDF Export Configuration`: one entry per configuration you saved, named like it.
1. Save the model, close it, reopen it, repeat step 3. Expect the same.
1. Legacy fallback: open a model saved by an exporter before per-configuration storage (only the attribute
   `URDF Export Configuration (v1.4)`), or in a copy delete the folder and the per-configuration attributes
   from the feature tree. Expect *loaded from the shared (legacy) data* in every configuration, and the
   same tree in all of them. Save in one configuration: only that configuration now reports *Settings saved*,
   the others still show the legacy data.
1. Non-ASCII: name the link `連桿_底座` and save. Reopen the exporter and the model. Expect the name unchanged
   (no `?` and no empty name). Also create a configuration named `配置_甲`, save a link there and switch back
   and forth.
1. Rename a configuration (`CFG_RED_ONLY` to `CFG_RENAMED`). Open the exporter with `CFG_RENAMED` active: expect
   the question whether to use the settings of `CFG_RED_ONLY`. Answer *No*: expect the legacy data or *new
   settings*, no error dialog. Without legacy data: cancel, open again and answer *Yes*: expect the tree of `CFG_RED_ONLY` and
   *Stored for this configuration*. Open again: expect no question. After the *No*, in the log expect a warning "URDF configuration
   attributes that match no SolidWorks configuration (a configuration may have been renamed): CFG_RED_ONLY".
1. Suppressed part: with `CFG_RED_ONLY` active and a link that holds the blue box (saved under the shared
   data), expect the missing-component warning only in that configuration.

**Part** (`BOX_BLUE.SLDPRT`, configurations `Short` and `Tall`), same ideas with the part exporter:

1. Activate `Short`, open the part exporter, change a visual colour, save. Activate `Tall`: expect *new
   settings* and the original colour. Change the colour differently, save.
1. Switch back and forth: each configuration shows its own colour. Save, close and reopen the part and repeat.
1. Legacy fallback and the status line behave as in steps 4 to 6 above.

**Save before opening the exporter**: if your build asks to save the model before the exporter opens (so that
the attributes are written to the file), accept it and check that the saved file reopens with the settings;
decline it and check that nothing is lost in the open session.

### Cleaning up

The live script cleans up after itself. After manual tests close the models without saving the copies and delete
them. The log file and the private build folder are yours to delete.

## Regression results of the example models

Each example folder with a committed package was copied, opened in SolidWorks 2023 and exported through the real
exporter forms (open with the saved link tree, next through the pages, export with meshes; OBJ+MTL for the OBJ
examples; once per SolidWorks configuration for `TWO_BOXES_PER_CONFIG`). Numbers were compared with the committed
files at 1e-9 relative tolerance, meshes by triangle count and bounding box. Build: master `ee4f946`; the two
part rows marked * were repeated with the fixes of issues 124 and 126.

| Model | Compared | Result |
|-------|----------|--------|
| `3_DOF_ARM` (STL) | URDF 146 numbers, CSV, 4 meshes | equivalent; mesh triangle counts differ by tessellation (volume within 0.04 %) |
| `3_DOF_ARM` (OBJ) | URDF 130 numbers, CSV, 4 OBJ, MTL colours | equivalent; the intermediate `.3dxml` files stay beside the OBJ (documented) |
| `4_WHEELER` | URDF 185 numbers, CSV, 5 meshes | equivalent |
| `ORIGINAL_3_DOF_ARM` | URDF, CSV, 4 meshes | differs, new output correct: the committed link inertia and meshes are stale. The exported mass and principal moments equal SolidWorks' own for each link; joint values equal the committed ones up to their 5-digit rounding and a gimbal-lock equivalent rpy |
| `TOY_BLOCK` (part)* | URDF, mesh | equivalent after the fixes; before them the products of inertia had wrong signs (issue 124) and an empty texture element was written (issue 126) |
| `BOX_RED`, `BOX_BLUE` (part, OBJ)* | URDF values, OBJ, MTL | equivalent (link and file names follow the package name typed in the form) |
| `TWO_BOXES_PER_CONFIG`, `CFG_RED_ONLY` | URDF, CSV, mesh | equivalent |
| `TWO_BOXES_PER_CONFIG`, `CFG_BOTH` | URDF, CSV, mesh | differs, new output correct: the committed centre of mass and inertia do not match its own mesh (y and z swapped); the exported values equal the tensor computed from the exported mesh |

After the first open every model has the `URDF Export Configuration` folder with one entry per SolidWorks
configuration, generated features (`URDF Reference`, `Origin_*`, `Axis_*`) at the root of the tree and no leftover
legacy attributes; no message box or exception dialog appeared.

## OBJ + MTL export regression (`scripts/regress_obj_export.py`)

One entry point for re-testing the OBJ + MTL export (see `OBJ_EXPORT.md`). Both modes print one `PASS`, `FAIL`,
`INFO` or `SKIP` line per check, then a summary table, and exit with a non-zero code when any check failed
(`INFO` lines are observations that do not fail the run; `SKIP` names a case that could not run). Both can write
the result as JSON (`--json <file>`) and as a Markdown table (`--markdown <file>`); the JSON holds
`mode`, `build`, `date`, `seconds`, `failed` and a list of `checks` (`case`, `check`, `status`, `detail`).

### Offline mode (no SolidWorks)

    python scripts/regress_obj_export.py --offline

Needs Python 3 and nothing else (standard library only). It finds the repository root from the script location, so
it can run from any directory and on a hosted CI runner (layer 2 of issue 123). It takes about a second. It reads
every committed package under `examples/` (every `urdf/*.urdf`) and checks:

* the URDF is well formed, joints connect existing links, there is one root link, every `package://` mesh path
  exists and the file is not empty;
* every OBJ parses, has vertices and faces, every face points at an existing vertex, the bounding box is finite
  and between 0.1 mm and 100 m; the OBJ files written equal the OBJ files the URDF references;
* the MTL file named by the OBJ exists, every `usemtl` has a material in it, `Kd` is within 0 to 1;
* the CSV has the same link names as the URDF, the URDF mass equals the CSV mass (1e-9 relative), the MTL `Kd`
  equals the CSV colour for links with one material, every mass is positive;
* the centre of mass lies inside the mesh box in the link frame (OBJ packages);
* where a model has an STL and an OBJ package (`3_DOF_ARM`), the links and the box and centre of each mesh in the
  link frame agree (0.2 mm plus 0.5 % of the size, because the two formats are tessellated separately).

`--examples <folder>` validates another folder with the same layout (this is how the checks themselves were tried
against deliberately broken copies).

### Live mode (your own SolidWorks)

    powershell -File scripts\test_build.ps1 -OutputDirectory <build folder>
    python scripts/regress_obj_export.py --live --dll <build folder> --launcher <launch_solidworks.py> ^
        --json result.json --markdown result.md

Requirements: Windows, SolidWorks 2023 or later with a licence, Python 3 with pywin32, the .NET Framework 4
`csc.exe` (it compiles `scripts/ObjRegressProbe.cs` against a copy of the build), and a build of `SW2URDF.dll` in
`<build folder>` (not registered). Expected run time: about 2.5 minutes (the first start of SolidWorks included).

* `--launcher` is the script that starts a new SolidWorks and writes `{"pid": ...}` to `--output` (it is called
  with `--launch --session-file <file> --output <file>`; `--launcher-python` names the Python that runs it).
  Alternatively `--pid <pid>` uses an instance you own that holds no documents; it is left running. The script
  never touches another instance.
* SolidWorks is hidden (`Visible = false`) for the whole run. Every message box of the exporter is recorded by
  the host program instead of being shown, the progress dialog is created off-screen, and no step needs a click.
  `--timeout` (default 1800 s) stops the run and kills what the script started; `--case-timeout` (default 300 s)
  limits one scenario.
* Everything happens in a scratch folder on copies of the repository examples and of the models the script builds
  (a textured box, a 3 mm box, a two-level assembly). Nothing in `examples/` is changed or saved. The scratch
  folder is deleted unless `--keep` is given; `--artifacts <folder>` copies the exported packages, each
  scenario's `probe.tsv` and the dialog screenshot out first. At the end only the instance the script started is
  closed.
* `--exe-hook <command>` runs a command on each program the script compiles before starting it (`{exe}` stands
  for the file), for machines that only run programs prepared in a particular way.
* `--build-commit <hash>` sets the commit written into the result (default: the checkout's `HEAD`).

Cases:

| Case | Content |
|------|---------|
| `TWO_BOXES assembly OBJ` | `TWO_BOXES_PER_CONFIG.SLDASM` (red and blue box), one link, two materials; also exported twice and with a cancelled run |
| `3_DOF_ARM assembly OBJ` | `3_DOF_ARM.SLDASM`, 4 links; also exported twice and with a cancelled run |
| `BOX_RED part OBJ`, `BOX_BLUE part OBJ` | the two parts, compared with the committed `*_description_obj` packages |
| `nested sub-assembly frame` | `SUB` (both boxes, coordinate system `Origin_sub` inside it) placed and turned by 90 degrees in `TOP`; one link whose frame is `Origin_sub <SUB-1>` |
| `very small model (3 mm box)` | part export of a 3 mm cube |
| `texture error path` | a box with an image texture appearance; exported into a fresh folder and into a folder that already holds an export |
| `OBJ progress dialog` | the real progress dialog at the process DPI (screenshot through `PrintWindow`, text measured against the controls, the Cancel button pressed) |

Checks per exported package (`PASS` or `FAIL` each):

* the URDF exists, its `package://` mesh paths exist and equal the files written (OBJ and MTL; the intermediate
  `.3dxml` is documented as left beside the OBJ, issue 130);
* vertex and face counts above 0, faces reference existing vertices, bounding box finite and plausible;
* every `usemtl` has a material in the MTL and `Kd` equals the SolidWorks colour (and the committed example MTL
  where there is one);
* OBJ volume and bounding box equal SolidWorks' own values (mass properties of the link's components, `GetBox` or
  `GetPartBox`) within 0.5 %;
* the URDF mass equals SolidWorks' mass; the centre of mass equals the one SolidWorks reports in the link frame
  and the centroid of the OBJ in the link frame;
* the mesh centre in the link frame equals the one of the STL export of the same link (0.2 mm plus 0.5 % of the
  size) and, for the nested case, the expected value;
* repeat: the second export into the same folder is the same (OBJ, MTL and the rest byte for byte, URDF and CSV
  equal to 1e-9 relative, because SolidWorks' mass properties carry noise near 1e-19);
* cancel: a cancelled export keeps the previous output byte for byte and leaves no temporary file;
* texture: no exception, a message in the SolidWorks language that names the link, the texture as the reason and
  what can be done (STL, 3DXML or no texture), no URDF, OBJ, MTL or CSV written into a fresh folder, the failure
  marker written, an existing OBJ, MTL and URDF kept byte for byte, and the converter's own message for the left-over 3DXML says that image textures are not supported.

How the host drives the export: it makes the same calls as the add-in (`ConfigurationSerialization`,
`ExportHelper`, `ObjConverter`, the progress dialog class). Two things the property page does before exporting have
to be done by a host that skips the page, and the host does them: it refreshes the parent references of the loaded
link tree and it generates the base frame `Origin_global` (and writes that name into the tree) before the robot
is built. A fresh tree and robot are built for every export, because an export rewrites the visual origins of the
robot it is given.

### What it does not cover

* Cancelling while a conversion is running: the models are small and the conversion finishes in milliseconds, so
  the live mode cancels with a token that is already cancelled (the previous output is kept) and checks that the
  dialog's Cancel button requests cancellation, but it does not click Cancel in the middle of a long conversion.
* The progress dialog is checked at the display scale of the machine it runs on (the result records it). The
  dialog uses a fixed pixel layout (issue 131); a run at 125 % or 150 % needs a machine with that setting. The
  clipping result is recorded as an observation and never fails the run.
* The property page and the export forms themselves (the example regression above drove them by hand);
  SolidWorks configurations other than the one saved active in the example; models with mirrored components; a very
  large model.
* Colour spaces and viewers (RViz, Gazebo): only the values in the MTL are compared.
* The hosted CI runner cannot run the live mode (no licence). Only `--offline` can.

### Result of a run

Master `48bb75f` (the private build was made from the next commit, which differs only in repository housekeeping
files), SolidWorks 2023 SP5, display scale 96 %, instance started by the script with the guarded launcher:
187 checks `PASS`, 0 `FAIL`, 13 `INFO`, run time 153 s. The offline mode ran 125 checks, all `PASS`.

| Case | Checks | Result |
|------|--------|--------|
| `TWO_BOXES assembly OBJ` | files and paths, counts, faces, MTL, volume and bounding box equal SolidWorks, mass, centre of mass (link frame and mesh centroid), colours red and blue, frame placement equals the STL export, repeat, cancel | 22 `PASS` |
| `3_DOF_ARM assembly OBJ` | the same for 4 links (volume within 0.4 % of SolidWorks because of tessellation, bounding box within 0.02 mm), bounding box and volume equal the committed `3_DOF_ARM_description_obj`, MTL colours, repeat, cancel | 69 `PASS` |
| `BOX_RED part OBJ` | the same for a part, committed example comparison | 22 `PASS` |
| `BOX_BLUE part OBJ` | the same for a part, committed example comparison | 22 `PASS` |
| `nested sub-assembly frame` | mesh in the link frame (centre 0.04375, 0, 0.0125 m, equal to the expected value and to the STL export), not empty, two materials, volume, box, mass, centre of mass | 20 `PASS` |
| `very small model (3 mm box)` | the same checks on a 27 mm3 part | 19 `PASS` |
| `texture error path` | clean failure, localized message naming the link, no half package, failure marker written, existing output kept, converter says textures are not supported | 8 `PASS` |
| `OBJ progress dialog` | dialog shown and captured, Cancel requests cancellation | 2 `PASS`; the text fits at 96 dpi (observation; issue 131 covers other scales) |
| setup | host program builds, instance started and hidden, extra models built | 3 `PASS` |

Observations (`INFO`, not failures):

* Every export shows the "Creating URDF Package ... at ..." message box of the exporter (the host records it).
* A cancelled assembly export shows the generic "Exporting the URDF failed unexpectedly" message, not one that
  says it was cancelled; the previous output is kept as required.
* In this run the failed texture export told the user only that the mesh could not be exported; the reason was in
  the converter's message and the log. Since issue 206 the message names the texture.
* A host that does not generate the base frame before building the robot gets the base link's inertia in the
  global frame while the mesh is in the link frame (the `TWO_BOXES` centre of mass then differs from SolidWorks'
  by a 90 degree turn). The add-in's property page generates the frame first, so the add-in itself is not
  affected. Any other caller that builds a robot without the page has to do the same.

## xacro vs URDF equivalence (`scripts/check_xacro_equivalence.py`)

Offline check for the optional xacro output discussed in issue 139: expanding a xacro with its default parameters
must give the same robot as the plain URDF. It needs Python 3 (standard library only) and, for the expansion
itself, the external `xacro` command or the xacro Python module (`pip install xacro`). It compares the two files semantically: link names
and count, joint names, types, parents and children, origins, axes, limits, inertial mass, origin and inertia,
visual and collision geometry and mesh filenames. Numbers are compared with a tolerance (`--tolerance`, default
1e-9); whitespace, attribute order, XML comments, link and joint order and number formatting (`1e-3` against
`0.001`) are ignored. Like `regress_obj_export.py` it prints one `PASS`, `FAIL` or `SKIP` line per file (a `FAIL`
is followed by the list of differences, each with its element path such as
`robot[x]/link[base]/inertial/mass@value`), then a summary table, and can write `--json` and `--markdown`.

    python scripts/check_xacro_equivalence.py                          # every examples/**/urdf/*.urdf, expanded with xacro
    python scripts/check_xacro_equivalence.py --pair a.urdf a.xacro        # a plain URDF against its xacro (repeatable)
    python scripts/check_xacro_equivalence.py --expanded a.urdf expanded.urdf   # against an already expanded file; no xacro needed
    python scripts/check_xacro_equivalence.py --identity               # each committed example against itself; no xacro needed

Exit codes: `0` everything checked passed; `1` at least one `FAIL` (including a file that cannot be read or
expanded); `2` bad command line; `3` nothing failed but at least one check was `SKIP`ped because xacro is not
installed, so the equivalence was **not** verified. A hosted CI job that must prove the equivalence has to treat
`3` as a failure. `--identity` proves that the parser reads every committed example; it says nothing about xacro.

The comparison logic is tested without xacro by `python scripts/test_xacro_equivalence.py` (identical files,
whitespace, attribute order, comment and number-format differences pass; a changed mass, origin, mesh path, a
missing joint or a renamed link fail).

The exporter writes the xacro as a robot macro: `<robot>.xacro` includes `<robot>_macro.xacro` and calls the macro
without arguments. `--pair a.urdf a.xacro` expands `a.xacro` with the xacro tool, which follows the include.
Without the tool, `default_macro_expansion(path)` in the same script gives the robot of `<robot>.xacro` with the
macro defaults (`${prefix}` empty, no parent joint, `$$` a literal `$`) and refuses any other layout; the form check
below uses it, and `test_xacro_equivalence.py` tests it.

## Link/joint tree of an exported robot (`scripts/urdf_tree.py`)

Shows and checks the tree of an exported `.urdf` (or `.xacro`, expanded with the xacro tool) without ROS. Python 3,
standard library only.

    python scripts/urdf_tree.py robot.urdf --text                    # the tree as text, like check_urdf
    python scripts/urdf_tree.py robot.urdf --pdf robot_tree.pdf      # the tree as a one-page PDF
    python scripts/urdf_tree.py robot.urdf --lang zh-TW              # console messages in Traditional Chinese
    python scripts/urdf_tree.py --examples --quiet --pdf trees       # every committed example, one PDF each

The PDF is laid out like the output of ROS `urdf_to_graphviz`: the root at the top, links as boxes, joints as blue
ellipses between their parent and child link, and the joint origin (`xyz`, `rpy`, six significant digits) on the
arrow from the parent link to the joint. A link or joint with an error is drawn red, with a warning orange, and the
problems are listed under the tree. The page uses the PDF base fonts, so text outside Latin-1 is written as `?`.

Errors (exit code 1): duplicate or empty names, an unknown joint type, a joint whose parent or child link is missing,
a joint from a link to itself, a link with two parent joints, no root or more than one root, a cycle, numbers that
cannot be read, a zero axis, a `revolute`/`prismatic` joint without `<limit>` (or without `effort`/`velocity`, or with
lower > upper), a `mimic` joint that does not exist, a mass that is not > 0, an inertia that is not positive definite,
and a mesh file (`package://` resolved next to the file or through `ROS_PACKAGE_PATH`, or relative) that does not
exist. Warnings: a moving joint without `<axis>` or with an axis that is not unit length, a limit range of zero, an
effort or velocity of 0, a link with geometry but no `<inertial>`, and principal inertias that break the triangle
inequality. A link without geometry and without `<inertial>` is a frame (sensor mount, slot, tool point) and is fine.

`python scripts/test_urdf_tree.py` tests every check, the tree layout, the PDF file and the command line, and checks that
every committed example has no errors.

The add-in writes the same PDF on every export, next to the robot file: `<package>/urdf/<robot>_tree.pdf` (assembly
and part export; for the xacro macro layout it draws the plain URDF before the macro wrapping). The C# port is
`SW2URDF/URDFExport/UrdfTree.cs` and `UrdfTreePdf.cs`; a failure to write the PDF is logged and does not fail the
export. `SW2URDF/Test/TestUrdfTree.cs` compares the port with this script through
`SW2URDF/Test/UrdfTree/reference.tsv` (findings, node labels and positions, and the SHA-256 of the PDF, for every
committed example and the crafted problem cases in that folder). After changing `urdf_tree.py` or the cases, rewrite
the reference and port the change:

    python scripts/make_urdf_tree_reference.py            # rewrite the reference
    python scripts/make_urdf_tree_reference.py --check    # exit 1 when it is not current (also run by test_urdf_tree.py)

The form check (`scripts/test_form_e2e.py`) expects the PDF in the packages of `hinge_plain`, `hinge_xacro`,
`hinge_model_only`, `multi_stl`, `multi_obj`, `part_stl` and `part_obj`: one page, every link and joint of the written
robot drawn (`tree.<scenario>`), and the same bytes as this script draws of the plain URDF (`tree.script.<scenario>`).

## Joint limits from limit mates (`scripts/LimitLiveProbe.cs`)

The live host compares the joint axis and the `<limit lower upper>` the exporter writes with the motion
SolidWorks really allows. The model is minimal: a base plate with a 10 mm boss (`LIM_BASE`) and an arm with a
14 mm hole (`LIM_ARM`), placed in `LIM_HINGE.SLDASM`. For each variant the host works on a copy of the three
files (renamed, so that they can be open beside the originals), builds the mates, drives the mate dimension to
its limits and measures how the arm moves (SolidWorks' own point transform, no matrix convention assumed), then
builds a base link and a child link with automatic joint detection, exports, parses the written URDF, converts the
written axis to the world frame and compares. Mates:

* hinge: concentric (boss/hole) + coincident (faces) + one angle limit mate, reference 90 degrees;
* slide: concentric + perpendicular (side faces, no turning) + one distance limit mate, reference 10 mm.

The host converts the written axis to the world frame and compares along it. Ranges are relative to the
pose the model is exported in.

Compile `LimitLiveProbe.cs` the way `scripts/ObjRegressProbe.cs` is compiled (references: `SW2URDF.dll` of a
private build, the two SolidWorks interop assemblies, `WindowsBase`, `PresentationFramework`, `System.Xml`) and run
it against a SolidWorks instance you own that holds no other document:
`LimitLiveProbe.exe <pid> <folder with the three unmated files> <out dir> [variant ...]`. Set the user profile
folder to a private one for the run if other exporters write the shared log at the same time.

| Variant | SolidWorks truth (along the written axis) | Written | Exported axis | Match |
|---------|-------------------------------------------|---------|---------------|-------|
| hinge, limits 60..180, reference 90 | -90..+30 deg | -90..+30 | world +Z | yes |
| hinge, 0..180, reference 90 | -90..+90 deg | -90..+90 | world +Z | yes |
| hinge, 60..180, `Flip` set | -30..+90 deg | -30..+90 | world +Z | yes |
| hinge, 60..180, anti-aligned | -90..+30 deg | -90..+30 | world +Z | yes |
| hinge, 60..180, faces picked in the other order | -90..+30 deg | -90..+30 | world +Z | yes |
| hinge, 60..180, exported at 120 degrees | -60..+60 deg | -60..+60 | world +Z | yes |
| hinge, 60..180, concentric mate anti-aligned | -30..+90 deg | -30..+90 | world -Z | yes |
| hinge, 60..180, base turned by 180 degrees about X | -30..+90 deg | -30..+90 | world -Z | yes |
| slide, distance 0..30 mm, reference 10 | -10..+20 mm | -10..+20 | world +Z | yes |
| slide, same, `Flip` set | -20..+10 mm | -20..+10 | world +Z | yes |
| slide, same, anti-aligned | -10..+20 mm | -10..+20 | world +Z | yes |
| slide, same, faces picked in the other order | -10..+20 mm | -10..+20 | world +Z | yes |
| slide, same, exported at 20 mm | -20..+10 mm | -20..+10 | world +Z | yes |
| slide, concentric mate anti-aligned | -20..+10 mm | -20..+10 | world -Z | yes |
| slide, base turned by 180 degrees about X | -10..+20 mm | -10..+20 | world -Z | yes |
| hinge, 60..180, dimension set by an equation (probe skipped, rule per mate type used) | -90..+30 deg | -90..+30 | world +Z | yes |
| slide, 0..30 mm, dimension set by an equation (probe skipped) | -10..+20 mm | -10..+20 | world +Z | yes |

Before the fixes of issue 149 the slide rows with the axis along +Z (and the rows with the axis along -Z) were
mirrored: the sign rule for angle mates was applied to distance mates, and the limits were not mirrored when the
written axis pointed the other way than the axis SolidWorks reported. The exporter now measures the direction
on the model (it moves the dimension of the limit mate a little inside its limits, looks at how the child moves
relative to the axis and puts the dimension back), mirrors the limits when the written axis is turned, and uses
the old rule only when the measurement is not possible. The sign rules are unit tested without SolidWorks in
`TestLimitFromMate`.

Putting the model back. In every variant the host also checks, with the same live run, that the dimension of the
limit mate, the pose of the child (origin and the three local axes) and the limits the mate reports are
unchanged after the direction probe (called on its own, parent fixed as in the exporter) and after the whole
export: 17 of 17 variants restored (dimension equal, pose within 1e-7 m, limits unchanged). The probe is skipped
(and the rule per mate type is used, with the dimension not touched) when an equation or global variable sets the
dimension, and also when the dimension is read-only, a driven (reference) dimension, from a design table or cannot
be read back (those four are covered by unit tests only, `TestLimitMateProbe`). If putting the dimension back
fails twice, the exporter shows a message with the mate name and values and writes the log.

Modified flag: SolidWorks marks the model modified as soon as a dimension is changed, and the API cannot clear
the flag again. Measured: on a saved (clean) model the probe alone turns the flag from clean to modified; when it is
skipped the flag stays as it was. In the export itself the model is already modified when the probe starts in all 17
variants (the exporter fixes and unfixes components and adds reference geometry before), so the probe does not
change the flag there.

Not covered: limit mates on advanced hinge/slider mates, joints whose parent is itself moving, limit mates
inside sub-assemblies (the dimension is looked up in the top-level document), several limit mates on one joint.


## Limit mates driven by equations (`scripts/test_limit_equations_live.py`)

`scripts/make_limit_equation_fixture.py` builds the minimal `LIMIT_EQUATIONS` model: a fixed plate, a hinge arm
with an angle limit mate (60 .. 180 deg) and a slide block with a distance limit mate (5 .. 30 mm). The global
variables `base_angle` and `base_dist` drive the value of each limit mate (`"D1@HINGE_LIMIT" = "base_angle"`,
`"D1@SLIDE_LIMIT" = "base_dist"`) and have their own values in the configurations `CFG_A` (90 deg, 10 mm) and
`CFG_B` (120 deg, 20 mm).

`scripts/test_limit_equations_live.py` builds the model in a temporary folder, compiles
`scripts/LimitEquationsLiveProbe.cs` against a built `SW2URDF.dll` and runs it. The probe reads each mate with the
exporter's own `ReadLimitMateValues` and compares the variations exactly with `(limit - value) * pi / 180` (or
`/ 1000` for mm) computed from the typed numbers, for: the global variables of `CFG_A`; plain equations
(`"base_angle" * 0.75 + 10.2`, `"base_dist" * 1.25`); a change of both variables followed by a rebuild; `CFG_B`;
`CFG_A` again. Usage: `python scripts/test_limit_equations_live.py --dll <folder> --launcher <launcher>` or
`--pid <pid>` of an instance you own with no open documents.

What the live run showed:

* When an equation or a global variable sets the value of an angle limit mate, SOLIDWORKS stores the evaluated
  value rounded to about 15 significant digits: 90 deg is stored as `1.5707963267949` rad, not pi/2. Without
  handling this, the limits were off in the 15th digit (`1.57079632679489` instead of `1.5707963267949`). Such a
  value is now put back on its decimal like a typed one. Distances came back exact.
* The feature data holds the new value right after a global variable changes, before the rebuild, so the
  exporter does not need to rebuild before it reads the limits.
* A limit mate has one dimension only, its value (`D1`). SOLIDWORKS rejects equations for the maximum and the
  minimum (`"D2@<mate>"`, `"$UPPERLIMIT_ANGLE@<mate>"`), and changing them through the feature data changes every
  configuration. Only a design table can give them other values per configuration, so the fixture types them.
## Export form, end to end (`scripts/test_form_e2e.py`)

One command that runs the manual export form checks without a person: it builds small models, opens the real
`AssemblyExportForm` with the real `ExportHelper`, switches units, types, changes pages and joints, exports through
the form's buttons and the Save As dialog, and checks the written files. Needs Windows, SolidWorks, Python 3 with
`pywin32`, the .NET Framework `csc.exe` and a folder with a built `SW2URDF.dll`.

    python scripts/test_form_e2e.py --dll <folder> --launcher <launch_solidworks.py> --out <new folder>
    python scripts/test_form_e2e.py --dll <folder> --pid <pid of your own empty SolidWorks> --out <new folder>
    python scripts/test_form_e2e.py --evaluate <folder of a run>     # check the recorded files again, no SolidWorks
    python scripts/test_form_e2e.py --prove <folder of a run>        # prove that the checks can fail, no SolidWorks

Output: a table on the console, `result.md` / `result.json` (check, expected, actual, result, proof file), and the
recorded files of every scenario (`probe.tsv`, `steps.txt`, the exported package). Exit code `0` nothing failed, `1` at
least one check failed, `3` the time limit was reached. A check that needs a feature the build does not have (angle
unit, `.xacro` name, 12 digit boxes; found by reflection) or a tool that is not installed (`xacro`) is `SKIPPED`.

Parts:

| File | Role |
|------|------|
| `make_form_fixtures.py` | the parts and the assemblies without mates |
| `FormE2eProbe.cs` | the host: adds and measures the mates (with `LimitLiveProbe.cs`), carries out the steps of a scenario in the form, reads the reference values from SolidWorks. Decides nothing |
| `test_form_e2e.py` | scenarios, expectations, result. All expectations come from the typed inputs, the measured motion of the arm, and SolidWorks mass properties and transforms, never from the exporter |
| `form_e2e_joints.py` | more scenarios and checks of `test_form_e2e.py`: limit mates, joint types, blank boxes, Cancel, 3DXML, the part form |
| `form_e2e_proofs.py` | one change per check that must make that check fail (those of `form_e2e_joints.py` are in that file) |

The models: a hinge with an angle limit mate (60 to 180 degrees, value 90), a slide with a distance limit mate (0 to
30 mm, value 10), the same slide without its limit mate, the hinge placed so that the arm lies on the assembly origin,
and an assembly with both, a fixed post and an L shaped block that is turned in the assembly and has a link frame that
is turned in another way. Further models are a hinge whose arm is locked to a block that comes first in the link, a hinge
whose arm is in a sub-assembly, an arm on the assembly origin that is fully defined, without a mate, or free in a plane,
an arm that can turn and slide, with a reference axis that has a Chinese name, and two instances of a sub-assembly with a
part that has an axis and a coordinate system of its own. All of them are made in the folder of
the run; only copies are exported.

Nothing appears on the user's desktop. The host runs on a Windows desktop of its own and refuses to run on another
one; every dialog there is answered by a watcher, recorded, and reported as a failure unless it is the Save As dialog.
The host has a time limit of 30 minutes for building the models and for each scenario (`--case-timeout`), the script
one for the whole run (`--timeout`). The limits only catch a call that never returns; a busy machine may need many
minutes for the models. `HKCU\Software\SW2URDF\AngleUnit` is written
to `angle_unit_before.json`, cleared before each scenario and put back at the end (also after a time limit). The
exporter log goes to a scratch folder. `--exe-hook` runs a command on the host program after it is compiled.

A run takes about 25 minutes, and SolidWorks grows with every model; use a fresh instance for every run. The script
stops when Windows has less than `--min-free-gb` (4) of memory left, so that other programs do not run out of it. With
little memory, run a few scenarios at a time with `--scenario` (repeatable) into one folder per run, copy the scenario
folders of all runs into the first one, and check them together with `--evaluate`. A new run builds the models again;
the checks compare within one scenario or between scenarios of the same geometry, so that this gives the same result.

A process on another desktop cannot see the Running Object Table of the user's desktop. The script binds to
`SolidWorks_PID_<pid>` and hands the interface over marshalled in a file; the host checks the process id again.

What it checks:

* hinge and slide: exact limit text in the URDF with the form untouched and left in degrees; the page texts in both
  units; the direction of the limits against the measured motion;
* no edit: untouched twice, pages and joints visited and the unit switched, form left in degrees: the same package.
  Joint elements are compared as text; masses and inertias within 2e-15 relative or 1e-18, because SolidWorks itself
  returns different last digits for two opened copies (a 12 digit rounding would be 1000 times larger);
* edits: typed with key presses, in degrees and radians; exact radian text in the URDF, and the page after unit switches
  and after the link page;
* several joints: boxes kept while switching, an edit of one joint changes only that joint in the URDF;
* slide: m stays m, only roll, pitch and yaw are converted;
* the unit is remembered by the next form;
* xacro: the robot file and its macro file, the include and the macro call, the macro with its defaults against the
  plain URDF, launch files (the expansion only when the `xacro` tool is installed);
* Export Model File Only writes no mesh; the full export one per link (STL; OBJ and MTL; 3DXML);
* limit mates on the second component of the child link and inside a sub-assembly; a child on the assembly origin;
* the joint type the user chose against what the mates allow: the URDF, or a message and no preview;
* blank limit boxes and the axis 0 0 0: one message, and the page stays; what is typed after the message counts;
* a joint made fixed, and made revolute again; Cancel on both pages and a new preview;
* an axis with a Chinese name: page, URDF, settings of the document and of the saved file;
* axis and coordinate system of a part inside a sub-assembly, for both instances of it (STL, OBJ, 3DXML);
* going between the two pages several times, with links and joints selected on the way: no value moves to another link;
* Export Model File Only when mesh files are missing: the question and its three answers; none when they exist;
* an export into the package of an earlier export: asked once whether to overwrite it; No writes nothing and keeps the form,
  Yes writes the package;
* a mesh origin typed on the link page moves the visual and the collision mesh in the link frame (STL, OBJ, 3DXML);
* an OBJ export that is refused because of a texture, and STL in the same form;
* saved settings: a value of the link on display, another configuration activated while the form is open, a configuration
  that was renamed;
* the part form (STL and OBJ) against SolidWorks;
* the URDF against SolidWorks, for every link: frame through the URDF joints, mass, center of mass, inertia tensor
  (put together from principal moments and axes, which have no sign convention), corners and bounding box of the
  visual and the collision mesh placed by the URDF; the joint axis against the boss it turns about.

Not covered, still for a person: whether the form looks good, dragging it between real monitors with different scaling,
the form inside the SolidWorks process (the PropertyManager page, its window as a child of SolidWorks), opening and
saving of the model around the export, and real mouse input.

## Known limitations

- Existing export tests (`TestExportHelper`) still write into the home folder and the example folders;
  the STL "file in use" failure described in `TestRunner/README.md` is not addressed here.
- The example was generated with SolidWorks 2023; opening it in older versions is not supported.
