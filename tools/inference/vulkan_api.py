#!/usr/bin/env python3
"""Writes the part of the Vulkan API that src/Darkraise/Inference/Vulkan uses, from the Khronos registry.

vulkan_api.py generate [--registry vk.xml]
vulkan_api.py check [--registry vk.xml]

Without --registry the pinned vk.xml is downloaded. Two files are written: the enums, structures and function tables of the
library, and the size and the offsets that this script computes for each structure, which a test compares with the compiler's.
A name that is missing in the lists below is added there, never in the files.
"""

import argparse
import hashlib
import os
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ElementTree
from typing import NamedTuple

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
API = os.path.join(ROOT, "src", "Darkraise", "Inference", "Vulkan", "Native", "VulkanApi.g.cs")
LAYOUTS = os.path.join(ROOT, "tests", "Darkraise.Core.Tests", "Inference", "Vulkan", "VulkanLayouts.g.cs")

VERSION = "1.4.309"
URL = "https://raw.githubusercontent.com/KhronosGroup/Vulkan-Headers/v1.4.309/registry/vk.xml"
SHA256 = "1adbeb17c00be04771aac41bbb33850ff83c3503b42dcb2a25a96b4fd79c7e07"
SIZE = 2782134

GLOBAL_FUNCTIONS = ["vkEnumerateInstanceVersion", "vkCreateInstance"]

INSTANCE_FUNCTIONS = [
    "vkDestroyInstance",
    "vkEnumeratePhysicalDevices",
    "vkGetPhysicalDeviceProperties",
    "vkGetPhysicalDeviceProperties2",
    "vkGetPhysicalDeviceFeatures2",
    "vkGetPhysicalDeviceMemoryProperties",
    "vkGetPhysicalDeviceMemoryProperties2",
    "vkGetPhysicalDeviceQueueFamilyProperties",
    "vkEnumerateDeviceExtensionProperties",
    "vkCreateDevice",
    "vkGetDeviceProcAddr",
]

DEVICE_FUNCTIONS = [
    "vkDestroyDevice",
    "vkGetDeviceQueue",
    "vkQueueSubmit2",
    "vkCreateSemaphore",
    "vkDestroySemaphore",
    "vkWaitSemaphores",
    "vkGetSemaphoreCounterValue",
    "vkCreateBuffer",
    "vkDestroyBuffer",
    "vkGetBufferMemoryRequirements",
    "vkGetBufferDeviceAddress",
    "vkAllocateMemory",
    "vkFreeMemory",
    "vkBindBufferMemory",
    "vkMapMemory",
    "vkCreateCommandPool",
    "vkDestroyCommandPool",
    "vkAllocateCommandBuffers",
    "vkFreeCommandBuffers",
    "vkBeginCommandBuffer",
    "vkEndCommandBuffer",
    "vkCreateShaderModule",
    "vkDestroyShaderModule",
    "vkCreatePipelineLayout",
    "vkDestroyPipelineLayout",
    "vkCreateComputePipelines",
    "vkDestroyPipeline",
    "vkCreateQueryPool",
    "vkDestroyQueryPool",
    "vkGetQueryPoolResults",
    "vkCmdBindPipeline",
    "vkCmdPushConstants",
    "vkCmdDispatch",
    "vkCmdDispatchIndirect",
    "vkCmdPipelineBarrier2",
    "vkCmdCopyBuffer",
    "vkCmdFillBuffer",
    "vkCmdResetQueryPool",
    "vkCmdWriteTimestamp2",
]

# A structure that one of these holds by value comes too. A pointer to any other becomes void*.
STRUCTURES = [
    "VkApplicationInfo",
    "VkInstanceCreateInfo",
    "VkExtensionProperties",
    "VkPhysicalDeviceProperties",
    "VkPhysicalDeviceProperties2",
    "VkPhysicalDeviceVulkan11Properties",
    "VkPhysicalDeviceVulkan13Properties",
    "VkPhysicalDeviceFeatures2",
    "VkPhysicalDeviceVulkan11Features",
    "VkPhysicalDeviceVulkan12Features",
    "VkPhysicalDeviceVulkan13Features",
    "VkPhysicalDeviceMemoryProperties",
    "VkPhysicalDeviceMemoryProperties2",
    "VkPhysicalDeviceMemoryBudgetPropertiesEXT",
    "VkQueueFamilyProperties",
    "VkDeviceQueueCreateInfo",
    "VkDeviceCreateInfo",
    "VkSemaphoreTypeCreateInfo",
    "VkSemaphoreCreateInfo",
    "VkSemaphoreWaitInfo",
    "VkSemaphoreSubmitInfo",
    "VkCommandBufferSubmitInfo",
    "VkSubmitInfo2",
    "VkBufferCreateInfo",
    "VkBufferDeviceAddressInfo",
    "VkMemoryRequirements",
    "VkMemoryAllocateFlagsInfo",
    "VkMemoryAllocateInfo",
    "VkCommandPoolCreateInfo",
    "VkCommandBufferAllocateInfo",
    "VkCommandBufferBeginInfo",
    "VkBufferCopy",
    "VkMemoryBarrier2",
    "VkDependencyInfo",
    "VkShaderModuleCreateInfo",
    "VkPushConstantRange",
    "VkPipelineLayoutCreateInfo",
    "VkSpecializationMapEntry",
    "VkSpecializationInfo",
    "VkPipelineShaderStageCreateInfo",
    "VkComputePipelineCreateInfo",
    "VkDispatchIndirectCommand",
    "VkQueryPoolCreateInfo",
]

# An enum without a value here becomes its number. VkResult always comes whole, for the messages.
VALUES = [
    "VK_PHYSICAL_DEVICE_TYPE_OTHER",
    "VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU",
    "VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU",
    "VK_PHYSICAL_DEVICE_TYPE_VIRTUAL_GPU",
    "VK_PHYSICAL_DEVICE_TYPE_CPU",
    "VK_QUEUE_GRAPHICS_BIT",
    "VK_QUEUE_COMPUTE_BIT",
    "VK_SUBGROUP_FEATURE_ARITHMETIC_BIT",
    "VK_SHADER_STAGE_COMPUTE_BIT",
    "VK_MEMORY_HEAP_DEVICE_LOCAL_BIT",
    "VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT",
    "VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT",
    "VK_MEMORY_PROPERTY_HOST_COHERENT_BIT",
    "VK_MEMORY_PROPERTY_HOST_CACHED_BIT",
    "VK_MEMORY_ALLOCATE_DEVICE_ADDRESS_BIT",
    "VK_BUFFER_USAGE_TRANSFER_SRC_BIT",
    "VK_BUFFER_USAGE_TRANSFER_DST_BIT",
    "VK_BUFFER_USAGE_STORAGE_BUFFER_BIT",
    "VK_BUFFER_USAGE_INDIRECT_BUFFER_BIT",
    "VK_BUFFER_USAGE_SHADER_DEVICE_ADDRESS_BIT",
    "VK_SHARING_MODE_EXCLUSIVE",
    "VK_SEMAPHORE_TYPE_TIMELINE",
    "VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT",
    "VK_COMMAND_BUFFER_LEVEL_PRIMARY",
    "VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT",
    "VK_PIPELINE_BIND_POINT_COMPUTE",
    "VK_PIPELINE_STAGE_2_DRAW_INDIRECT_BIT",
    "VK_PIPELINE_STAGE_2_COMPUTE_SHADER_BIT",
    "VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT",
    "VK_PIPELINE_STAGE_2_COPY_BIT",
    "VK_PIPELINE_STAGE_2_CLEAR_BIT",
    "VK_PIPELINE_STAGE_2_HOST_BIT",
    "VK_ACCESS_2_INDIRECT_COMMAND_READ_BIT",
    "VK_ACCESS_2_SHADER_READ_BIT",
    "VK_ACCESS_2_SHADER_WRITE_BIT",
    "VK_ACCESS_2_TRANSFER_READ_BIT",
    "VK_ACCESS_2_TRANSFER_WRITE_BIT",
    "VK_ACCESS_2_HOST_READ_BIT",
    "VK_QUERY_TYPE_TIMESTAMP",
    "VK_QUERY_RESULT_64_BIT",
    "VK_QUERY_RESULT_WAIT_BIT",
]

# C name: (C# name, bytes); every one is aligned to its size.
PRIMITIVES = {
    "char": ("byte", 1),
    "uint8_t": ("byte", 1),
    "uint16_t": ("ushort", 2),
    "int32_t": ("int", 4),
    "uint32_t": ("uint", 4),
    "float": ("float", 4),
    "int64_t": ("long", 8),
    "uint64_t": ("ulong", 8),
    "size_t": ("nuint", 8),
    "void": ("void", 0),
}

HEADER = f"""// <auto-generated>
// Written by tools/inference/vulkan_api.py from vk.xml {VERSION},
// Copyright 2015-2025 The Khronos Group Inc., Apache-2.0 OR MIT.
// </auto-generated>
#nullable enable
"""


class ApiError(Exception):
    pass


class Member(NamedTuple):
    type: str
    name: str
    pointers: int
    count: int
    value: str | None


class Layout(NamedTuple):
    size: int
    alignment: int
    offsets: list[int]


def words(name):
    return re.sub(r"(?<=[a-z0-9])(?=[A-Z])", "_", name).upper()


def is_vulkan(element):
    return "vulkan" in element.get("api", "vulkan").split(",")


class Registry:
    """What the script needs of vk.xml, for 64-bit programs."""

    def __init__(self, text):
        root = ElementTree.fromstring(text)
        self.types = {}
        for element in root.iterfind("types/type"):
            name = element.get("name") or element.findtext("name")
            if name and is_vulkan(element):
                self.types[name] = element
        self.flags_of = {}
        for name, element in self.types.items():
            bits = element.get("requires") or element.get("bitvalues")
            if element.get("category") == "bitmask" and bits:
                self.flags_of[bits] = name

        self.commands = {}
        for element in root.iterfind("commands/command"):
            if element.find("proto") is not None and is_vulkan(element):
                self.commands[element.findtext("proto/name")] = element

        self.constants = {}
        # Value name: (enum, number). Results that every driver can give are also in core_results.
        self.values = {}
        self.wide = set()
        aliases = {}
        core_results = []
        for group in root.iterfind("enums"):
            if group.get("name") == "API Constants":
                self.constants = {e.get("name"): e.get("value") for e in group.iterfind("enum") if e.get("value")}
                continue
            if group.get("bitwidth") == "64":
                self.wide.add(group.get("name"))
            for element in group.iterfind("enum"):
                self._add_value(element, group.get("name"), None, aliases)
                if group.get("name") == "VkResult" and not element.get("alias"):
                    core_results.append(element.get("name"))
        for parent in [*root.iterfind("feature"), *root.iterfind("extensions/extension")]:
            for element in parent.iterfind("require/enum"):
                if not element.get("extends") or not is_vulkan(element) or not is_vulkan(parent):
                    continue
                self._add_value(element, element.get("extends"), parent.get("number"), aliases)
                if parent.tag == "feature" and element.get("extends") == "VkResult" and not element.get("alias"):
                    core_results.append(element.get("name"))
        for name, target in aliases.items():
            while target in aliases:
                target = aliases[target]
            if target in self.values:
                self.values.setdefault(name, self.values[target])
        self.core_results = list(dict.fromkeys(core_results))

    def _add_value(self, element, enum, number, aliases):
        name = element.get("name")
        if element.get("alias"):
            aliases[name] = element.get("alias")
        elif element.get("bitpos"):
            self.values[name] = (enum, 1 << int(element.get("bitpos")))
        elif element.get("value"):
            self.values[name] = (enum, int(element.get("value"), 0))
        elif element.get("offset"):
            extension = int(element.get("extnumber") or number)
            value = 1_000_000_000 + (extension - 1) * 1000 + int(element.get("offset"))
            self.values[name] = (enum, -value if element.get("dir") == "-" else value)

    def members(self, name):
        element = self.types.get(name)
        if element is None or element.get("category") != "struct" or element.get("alias"):
            raise ApiError(f"{name} is no structure of the registry")
        return [self._declaration(m, name) for m in element.iterfind("member") if is_vulkan(m)]

    def parameters(self, name):
        if name not in self.commands:
            raise ApiError(f"{name} is no function of the registry")
        return [self._declaration(p, name) for p in self.commands[name].iterfind("param") if is_vulkan(p)]

    def _declaration(self, element, owner):
        name = element.findtext("name")
        text = "".join("" if part.tag == "comment" else "".join(part.itertext()) + (part.tail or "") for part in element)
        after = text.split(name, 1)[1] if name in text else ""
        count = 0
        if "[" in after:
            sizes = re.findall(r"\[(\w+)\]", after)
            if len(sizes) != 1:
                raise ApiError(f"{owner}.{name} has more than one dimension")
            count = int(self.constants.get(sizes[0], sizes[0]))
        elif ":" in after:
            raise ApiError(f"{owner}.{name} is a bit field")
        return Member(element.findtext("type"), name, text.count("*"), count, element.get("values"))


class Generator:
    def __init__(self, registry, functions, structures, values):
        self.registry = registry
        self.functions = functions
        self.enums = {}
        for name in [*registry.core_results, *values]:
            if name not in registry.values:
                raise ApiError(f"{name} is no value of the registry")
            enum, number = registry.values[name]
            self.enums.setdefault(registry.flags_of.get(enum, enum), []).append((name, enum, number))
        self.structures = []
        self.listed = set(structures)
        for name in structures:
            self._add_structure(name)
        for name in self.structures:
            for member in registry.members(name):
                if member.name == "sType":
                    if not member.value:
                        raise ApiError(f"{name} has no single structure type")
                    kind, number = registry.values[member.value]
                    self.enums.setdefault(kind, []).append((member.value, kind, number))
        self.arrays = {}

    def _add_structure(self, name):
        if name in self.structures:
            return
        for member in self.registry.members(name):
            if member.pointers == 0 and self._category(member.type) in ("struct", "union"):
                self._add_structure(member.type)
        self.structures.append(name)

    def _category(self, name):
        element = self.registry.types.get(name)
        return None if element is None else element.get("category")

    def value_type(self, name):
        """The C# name of a type and its bytes; None for the bytes of a structure."""
        if name in PRIMITIVES:
            return PRIMITIVES[name]
        element = self.registry.types.get(name)
        if element is None:
            raise ApiError(f"{name} is no type of the registry")
        category = element.get("category")
        if category == "struct":
            return name, None
        if category == "handle":
            return ("nint" if "NON_DISPATCHABLE" not in "".join(element.itertext()) else "ulong"), 8
        if category == "basetype":
            return self.value_type(element.findtext("type"))
        if category in ("enum", "bitmask"):
            owner = self.registry.flags_of.get(name, name)
            wide = name in self.registry.wide or (category == "bitmask" and element.findtext("type") == "VkFlags64")
            if owner in self.enums:
                return owner, 8 if wide else 4
            return ("ulong" if wide else "uint" if category == "bitmask" or owner != name else "int"), 8 if wide else 4
        raise ApiError(f"{name} is of the kind {category}, which this script does not know")

    def member_type(self, member):
        if member.pointers:
            element = self.registry.types.get(member.type)
            unknown = element is not None and (
                element.get("category") in ("struct", "union", "funcpointer")
                and member.type not in self.structures
                or element.get("category") is None
                and member.type not in PRIMITIVES
            )
            return ("void" if unknown else self.value_type(member.type)[0]) + "*" * member.pointers
        if self._category(member.type) == "funcpointer":
            return "nint"
        return self.value_type(member.type)[0]

    def layout(self, name):
        """Size, alignment and offsets as C gives them to a 64-bit program."""
        offset = 0
        largest = 1
        offsets = []
        for member in self.registry.members(name):
            if member.pointers or self._category(member.type) == "funcpointer":
                size = alignment = 8
            else:
                size = self.value_type(member.type)[1]
                alignment = size
                if size is None:
                    size, alignment, _ = self.layout(member.type)
            offset = -(-offset // alignment) * alignment
            offsets.append(offset)
            offset += size * (member.count or 1)
            largest = max(largest, alignment)
        return Layout(-(-offset // largest) * largest, largest, offsets)

    def api(self):
        lines = [
            HEADER + "#pragma warning disable CS0649 // Vulkan writes the fields that no code here does.",
            "using System.Runtime.CompilerServices;",
            "using System.Runtime.InteropServices;",
            "",
            "namespace Darkraise.Inference.Vulkan.Native;",
        ]
        for enum in sorted(self.enums):
            lines += self._enum(enum)
        for name in self.structures:
            lines += self._structure(name)
        for (element, count), name in self.arrays.items():
            lines += ["", f"[InlineArray({count})]", f"internal struct {name}", "{", f"    internal {element} First;", "}"]
        for title, names in self.functions.items():
            lines += self._functions(title, names)
        return "\n".join(lines) + "\n"

    def _enum(self, name):
        entries = sorted(dict.fromkeys(self.enums[name]), key=lambda entry: (entry[2], entry[0]))
        bits = entries[0][1]
        is_flags = bits != name or self._category(name) == "bitmask"
        base = "ulong" if bits in self.registry.wide else "uint" if is_flags else "int"
        lines = ["", "[Flags]"] if is_flags else [""]
        lines += [f"internal enum {name}" + ("" if base == "int" else f" : {base}"), "{"]
        for value, _, number in entries:
            text = f"0x{number:X}" if is_flags else str(number)
            lines.append(f"    {self._value_name(value, bits)} = {text},")
        return lines + ["}"]

    @staticmethod
    def _value_name(value, enum):
        # The results keep their names, which the messages show.
        if enum == "VkResult":
            return value
        prefix = re.sub(r"_FLAG_BITS(_2)?$", r"\1", words(re.sub(r"FlagBits2$", "FlagBits_2", enum)))
        rest = value.removeprefix(prefix + "_").removesuffix("_BIT")
        if rest == value:
            raise ApiError(f"{value} does not begin with {prefix}")
        name = "".join(part.capitalize() for part in rest.split("_"))
        return name if name[0].isalpha() else "Bits" + name

    def _structure(self, name):
        lines = ["", "[StructLayout(LayoutKind.Sequential)]", f"internal unsafe struct {name}", "{"]
        members = self.registry.members(name)
        for member in members:
            kind = self.member_type(member)
            if member.count == 0:
                lines.append(f"    internal {kind} {member.name};")
            elif kind in ("byte", "uint", "float", "int", "ulong"):
                lines.append(f"    internal fixed {kind} {member.name}[{member.count}];")
            else:
                array = self.arrays.setdefault((kind, member.count), f"{kind}Array{member.count}")
                lines.append(f"    internal {array} {member.name};")
        if members[0].name == "sType":
            value = self._value_name(members[0].value, "VkStructureType")
            lines += ["", f"    public {name}() => sType = VkStructureType.{value};"]
        return lines + ["}"]

    def _functions(self, title, names):
        lines = ["", f"internal sealed unsafe class {title}(Func<string, nint> find)", "{"]
        for name in names:
            types = [self.member_type(parameter) for parameter in self.registry.parameters(name)]
            result = self.registry.commands[name].findtext("proto/type")
            # Its type in the registry is a pointer to a function without parameters.
            types.append("nint" if result == "PFN_vkVoidFunction" else self.value_type(result)[0])
            pointer = f"delegate* unmanaged<{', '.join(types)}>"
            lines.append(f'    internal readonly {pointer} {name} = ({pointer})VulkanLoader.Require(find, "{name}");')
        return lines + ["}"]

    def layouts(self):
        lines = [
            HEADER + "using Darkraise.Inference.Vulkan.Native;",
            "",
            "namespace Darkraise.Tests.Inference.Vulkan;",
            "",
            "/// <summary>The size and the offsets that the script computed, and those that the compiler gives.</summary>",
            "internal static unsafe class VulkanLayouts",
            "{",
            "    internal static List<(string Place, int Expected, long Actual)> All()",
            "    {",
            "        List<(string, int, long)> all = [];",
        ]
        for name in self.structures:
            layout = self.layout(name)
            lines += [
                "        {",
                f"            {name} value = default;",
                "            byte* start = (byte*)&value;",
                f'            all.Add(("{name}", {layout.size}, sizeof({name})));',
            ]
            for member, offset in zip(self.registry.members(name), layout.offsets, strict=True):
                is_fixed = member.count and self.member_type(member) in ("byte", "uint", "float", "int", "ulong")
                address = f"value.{member.name}" if is_fixed else f"&value.{member.name}"
                lines.append(f'            all.Add(("{name}.{member.name}", {offset}, (byte*){address} - start));')
            lines.append("        }")
        lines += ["        return all;", "    }", "}"]
        return "\n".join(lines) + "\n"


def read_registry(path):
    if path:
        with open(path, "rb") as file:
            data = file.read()
    else:
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "vk.xml")
            command = ["curl", "--fail", "--location", "--silent", "--show-error", "--proto", "=https", "--max-time", "120"]
            command += ["--max-filesize", str(SIZE), "--output", path, URL]
            if subprocess.run(command, check=False).returncode != 0:
                raise ApiError(f"{URL} could not be downloaded")
            with open(path, "rb") as file:
                data = file.read()
    digest = hashlib.sha256(data).hexdigest()
    if digest != SHA256:
        raise ApiError(f"vk.xml has sha256 {digest}, the pin says {SHA256}")
    return data


def outputs(data):
    functions = {
        "VulkanGlobalFunctions": GLOBAL_FUNCTIONS,
        "VulkanInstanceFunctions": INSTANCE_FUNCTIONS,
        "VulkanDeviceFunctions": DEVICE_FUNCTIONS,
    }
    generator = Generator(Registry(data), functions, STRUCTURES, VALUES)
    return {API: generator.api(), LAYOUTS: generator.layouts()}


def main(argv):
    parser = argparse.ArgumentParser(prog="vulkan_api.py")
    parser.add_argument("command", choices=["generate", "check"])
    parser.add_argument("--registry", help="a vk.xml that is already here")
    args = parser.parse_args(argv)
    try:
        files = outputs(read_registry(args.registry))
    except ApiError as error:
        print(f"vulkan_api.py: {error}", file=sys.stderr)
        return 1

    stale = []
    for path, text in files.items():
        if args.command == "generate":
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as file:
                file.write(text)
            continue
        current = ""
        if os.path.exists(path):
            with open(path, encoding="utf-8") as file:
                current = file.read()
        if current != text:
            stale.append(os.path.relpath(path, ROOT))
    if stale:
        print(f"vulkan_api.py: not what the script writes: {', '.join(stale)}", file=sys.stderr)
    return 1 if stale else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
