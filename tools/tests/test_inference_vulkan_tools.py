import contextlib
import io
import os
import shutil
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "inference"))

import shaders  # noqa: E402
import vulkan_api  # noqa: E402

REGISTRY = """<registry>
<types>
  <type name="uint32_t"/><type name="uint8_t"/><type name="float"/><type name="void"/>
  <type name="VkStructureType" category="enum"/><type name="VkResult" category="enum"/>
  <type name="VkThingFlagBits" category="enum"/><type name="VkThingFlagBits2" category="enum"/>
  <type category="basetype">typedef <type>uint32_t</type> <name>VkFlags</name>;</type>
  <type category="basetype">typedef <type>uint64_t</type> <name>VkFlags64</name>;</type>
  <type category="basetype">typedef <type>uint64_t</type> <name>VkDeviceSize</name>;</type>
  <type requires="VkThingFlagBits" category="bitmask">typedef <type>VkFlags</type> <name>VkThingFlags</name>;</type>
  <type bitvalues="VkThingFlagBits2" category="bitmask">typedef <type>VkFlags64</type> <name>VkThingFlags2</name>;</type>
  <type category="handle"><type>VK_DEFINE_HANDLE</type>(<name>VkDevice</name>)</type>
  <type category="handle"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkThing</name>)</type>
  <type category="struct" name="VkInner">
    <member><type>uint8_t</type> <name>small</name></member>
    <member><type>VkDeviceSize</type> <name>size</name><comment>a [comment] of 3 : words*</comment></member>
  </type>
  <type category="struct" name="VkOther"><member><type>float</type> <name>x</name></member></type>
  <type category="struct" name="VkInfo">
    <member values="VK_STRUCTURE_TYPE_INFO"><type>VkStructureType</type> <name>sType</name></member>
    <member>const <type>void</type>* <name>pNext</name></member>
    <member><type>uint8_t</type> <name>text</name>[<enum>VK_MAX_TEXT</enum>]</member>
    <member><type>VkThingFlags2</type> <name>wide</name></member>
    <member><type>VkThingFlagBits</type> <name>one</name></member>
    <member><type>VkInner</type> <name>inner</name>[2]</member>
    <member>const <type>VkOther</type>* <name>pOther</name></member>
    <member api="vulkansc"><type>float</type> <name>safety</name></member>
    <member><type>VkThing</type> <name>thing</name></member>
    <member><type>uint32_t</type> <name>last</name></member>
  </type>
  <type category="struct" name="VkBits"><member><type>uint32_t</type> <name>mask</name>:24</member></type>
</types>
<enums name="API Constants"><enum value="5" name="VK_MAX_TEXT"/></enums>
<enums name="VkResult" type="enum">
  <enum value="0" name="VK_SUCCESS"/><enum value="-4" name="VK_ERROR_DEVICE_LOST"/>
</enums>
<enums name="VkThingFlagBits" type="bitmask"><enum bitpos="3" name="VK_THING_HOT_BIT"/></enums>
<enums name="VkThingFlagBits2" type="bitmask" bitwidth="64"><enum bitpos="33" name="VK_THING_2_VERY_COLD_BIT"/></enums>
<enums name="VkStructureType" type="enum"/>
<commands>
  <command><proto><type>VkResult</type> <name>vkMakeThing</name></proto>
    <param><type>VkDevice</type> <name>device</name></param>
    <param>const <type>VkInfo</type>* <name>pInfo</name></param>
    <param>const <type>VkOther</type>* <name>pOther</name></param>
    <param><type>VkThingFlags</type> <name>flags</name></param>
    <param><type>VkThing</type>* <name>pThing</name></param>
  </command>
</commands>
<feature api="vulkan" number="1.3"><require>
  <enum offset="2" extnumber="3" extends="VkStructureType" name="VK_STRUCTURE_TYPE_INFO"/>
  <enum offset="1" extnumber="3" dir="-" extends="VkResult" name="VK_ERROR_NEW"/>
</require></feature>
<feature api="vulkansc" number="1.0"><require>
  <enum offset="9" extnumber="3" dir="-" extends="VkResult" name="VK_ERROR_SAFETY"/>
</require></feature>
</registry>"""


def quietly(call, *arguments):
    error = io.StringIO()
    with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(error):
        return call(*arguments), error.getvalue()


class VulkanApiTests(unittest.TestCase):
    def generate(self, structures=("VkInfo",), values=("VK_THING_HOT_BIT", "VK_THING_2_VERY_COLD_BIT")):
        registry = vulkan_api.Registry(REGISTRY)
        return vulkan_api.Generator(registry, {"Functions": ["vkMakeThing"]}, structures, values)

    def test_layouts_are_those_of_c(self):
        generator = self.generate()
        self.assertEqual(["VkInner", "VkInfo"], generator.structures)
        self.assertEqual((16, 8, [0, 8]), generator.layout("VkInner"))
        self.assertEqual((96, 8, [0, 8, 16, 24, 32, 40, 72, 80, 88]), generator.layout("VkInfo"))

    def test_the_code_has_what_was_asked_for(self):
        code = self.generate().api()
        for line in (
            "internal enum VkThingFlags2 : ulong",
            "    VeryCold = 0x200000000,",
            "    VK_ERROR_NEW = -1000002001,",
            "    Info = 1000002002,",
            "    internal fixed byte text[5];",
            "    internal VkThingFlags2 wide;",
            "    internal VkThingFlags one;",
            "    internal VkInnerArray2 inner;",
            "    internal void* pOther;",
            "    public VkInfo() => sType = VkStructureType.Info;",
            "    internal readonly delegate* unmanaged<nint, VkInfo*, void*, VkThingFlags, ulong*, VkResult> vkMakeThing",
        ):
            self.assertIn(line, code)
        for name in ("safety", "SAFETY", "VkOther"):
            self.assertNotIn(name, code)

    def test_what_the_registry_has_not_is_refused(self):
        for structures, values, message in (
            (["VkNothing"], [], "VkNothing"),
            (["VkBits"], [], "bit field"),
            ([], ["VK_NOTHING_BIT"], "VK_NOTHING_BIT"),
        ):
            with self.subTest(message), self.assertRaisesRegex(vulkan_api.ApiError, message):
                self.generate(structures, values)

    def test_another_registry_is_refused(self):
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "vk.xml")
            with open(path, "w", encoding="utf-8") as file:
                file.write(REGISTRY)
            code, error = quietly(vulkan_api.main, ["check", "--registry", path])
        self.assertEqual(1, code)
        self.assertIn("the pin says", error)


class ShadersTests(unittest.TestCase):
    MODULES = "// module twice_a: A B=2\n// module twice_b:\nvoid main() {}\n"

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = folder.name
        self.write("one.comp", '#include "shared.glsl"\n')
        self.write("twice.comp", self.MODULES)
        self.write("shared.glsl", "// shared\n")

    def write(self, name, text, newline="\n"):
        with open(os.path.join(self.folder, name), "w", encoding="utf-8", newline=newline) as file:
            file.write(text)

    def build(self):
        compiled = []

        def fake(folder, source, macros):
            compiled.append((source, macros))
            return b"\x03\x02\x23\x07" * 5

        with mock.patch.object(shaders, "compile_module", fake), mock.patch.object(shaders, "require_tools"):
            code, error = quietly(shaders.main, ["build", "--folder", self.folder])
        self.assertEqual((0, ""), (code, error))
        return compiled

    def check(self):
        return quietly(shaders.main, ["check", "--folder", self.folder])

    def test_a_module_for_each_line(self):
        self.assertEqual([("one.comp", []), ("twice.comp", ["A", "B=2"]), ("twice.comp", [])], self.build())
        self.assertEqual((0, ""), self.check())

    def test_check_fails_after_a_changed_source(self):
        self.build()
        for name, text in (("one.comp", "void main() {}\n"), ("shared.glsl", "// other\n"), ("new.glsl", "\n")):
            with self.subTest(name):
                self.write(name, text)
                code, error = self.check()
                self.assertEqual(1, code)
                self.assertIn(name, error)
                self.build()
                self.assertEqual((0, ""), self.check())
        os.remove(os.path.join(self.folder, "new.glsl"))
        self.assertEqual(1, self.check()[0])

    def test_line_ends_do_not_matter(self):
        self.build()
        self.write("twice.comp", self.MODULES, newline="\r\n")
        self.assertEqual((0, ""), self.check())

    def test_a_missing_or_damaged_file_fails(self):
        self.assertEqual(1, self.check()[0])
        self.build()
        path = os.path.join(self.folder, "shaders.bin")
        with open(path, "rb") as file:
            data = file.read()
        for damaged in (data[:-20], b"no gzip", b""):
            with open(path, "wb") as file:
                file.write(damaged)
            code, error = self.check()
            self.assertEqual((1, True), (code, error.startswith("shaders.py: ")))

    def test_two_modules_of_one_name_are_refused(self):
        self.write("one.comp", "// module twice_a:\n")
        with self.assertRaisesRegex(shaders.ShaderError, "twice_a"):
            shaders.modules_of(shaders.read_sources(self.folder))

    def test_other_versions_of_the_tools_are_refused(self):
        with mock.patch.object(shaders, "run", return_value="Glslang Version: 11:15.1.0\n"):
            with self.assertRaisesRegex(shaders.ShaderError, "glslangValidator has another version"):
                shaders.require_tools()

    def test_the_committed_file_is_fresh(self):
        self.assertEqual((0, ""), quietly(shaders.main, ["check"]))

    @unittest.skipUnless(all(map(shutil.which, shaders.TOOLS)), "the shader tools are not installed")
    def test_the_real_tools(self):
        try:
            shaders.require_tools()
        except shaders.ShaderError as error:
            self.skipTest(str(error))
        self.assertEqual(b"\x03\x02\x23\x07", shaders.compile_module(shaders.FOLDER, "elementwise.comp", [])[:4])
        self.write("one.comp", "#version 460\nvoid main() { wrong; }\n")
        code, error = quietly(shaders.main, ["build", "--folder", self.folder])
        self.assertEqual(1, code)
        self.assertIn("one.comp", error)


if __name__ == "__main__":
    unittest.main()
