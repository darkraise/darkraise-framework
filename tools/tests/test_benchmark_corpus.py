import os
import re
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PNG_BENCH = os.path.join(ROOT, "tools", "benchmarks", "png_bench.c")


class PngBenchSourceTests(unittest.TestCase):
    def test_encode_sets_every_deflate_setting(self):
        with open(PNG_BENCH, encoding="utf-8") as f:
            source = f.read()
        for pattern in (
            r"png_set_compression_level\(\s*\w+\s*,\s*Z_DEFAULT_COMPRESSION\s*\)",
            r"png_set_compression_strategy\(\s*\w+\s*,\s*Z_DEFAULT_STRATEGY\s*\)",
            r"png_set_compression_window_bits\(\s*\w+\s*,\s*15\s*\)",
            r"png_set_compression_mem_level\(\s*\w+\s*,\s*8\s*\)",
            r"png_set_compression_buffer_size\(\s*\w+\s*,\s*1048576\s*\)",
            r"png_set_filter\(\s*\w+\s*,\s*0\s*,\s*PNG_ALL_FILTERS\s*\)",
        ):
            with self.subTest(pattern=pattern):
                self.assertRegex(source, pattern)


if __name__ == "__main__":
    unittest.main()
