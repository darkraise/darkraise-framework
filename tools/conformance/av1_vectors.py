"""Writes AV1 test vectors: for each named kernel, runs av1_vectors (libaom's own functions on seeded inputs, built by
avif_build.py) and writes <kernel>.json, one case per line, into the output directory.

    python3 tools/conformance/av1_vectors.py <kernel>... [--out DIR]

DIR defaults to tests/assets/verification/av1-vectors. A file is refused above 2 MiB, or when its kernel or libaom
version is not the requested one and the pinned one.

The kernel av1-headers runs no libaom: it is av1_headers.py's record of every case of the av1-streams conformance
corpus, each with the case's SHA-256 so a test can tell a stale record from a changed case. A case whose headers
av1_headers.py refuses carries the refusal as "error"."""

import argparse
import hashlib
import json
import os
import struct
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import av1_headers  # noqa: E402
import avif_build  # noqa: E402

DEFAULT_OUT = os.path.join(os.path.dirname(os.path.dirname(HERE)), "tests", "assets", "verification", "av1-vectors")
HEADER_KERNEL = "av1-headers"
HEADER_SOURCE = "conformance/av1-streams"
HEADER_CORPUS = os.path.join(os.path.dirname(DEFAULT_OUT), *HEADER_SOURCE.split("/"))
MAX_BYTES = 2 * 1024 * 1024
TIMEOUT_SECONDS = 3600


class VectorError(Exception):
    pass


# rd-math's site table: every transcendental call in the libaom 3.14.1 files the AV1 port covers (rd.c, rdopt.c,
# intra_mode_search.c, tx_search.c, partition_search.c, partition_strategy.c, pickcdef.c, pickrst.c, picklpf.c,
# ratectrl.c, model_rd.h, ml.c, cnn.c, nonrd_pickmode.c, nonrd_opt.c, encodeframe*.c, allintra_vis.c, entenc.c), as
# all-intra speed 6 (SEARCH_PARTITION) and speed 9 (VAR_BASED_PARTITION, nonrd pick mode) reach it at tune=psnr with
# delta-q off. The reached sites are written into rd-math.json with their tolerance in units in the last place of the
# result (0: equal); Av1MathTests reads them from there.
RD_MATH_SITES = {
    "rd-mult": {
        "tolerance": 0,
        "reason": "rd.c av1_compute_rd_mult (the RD lambda): an integer from q * q times 3.3 + 0.0015 * q in double "
                  "arithmetic, truncated; basic IEEE operations only, so the port must be equal",
    },
    "log-dc-q-square": {
        "tolerance": 0,
        "reason": "partition_strategy.c intra_mode_cnn_partition (speed 6, intra_cnn_based_part_prune_level 2) and "
                  "tx_search.c ml_predict_intra_tx_depth_prune (speed 6, prune_intra_tx_depths_using_nn 1): "
                  "log1pf of the squared 8-bit dc step over 256; the vectors enumerate its whole domain (every "
                  "qindex at every depth), so the port is held equal on every value it can be called with",
    },
    "log-source-variance": {
        "tolerance": 1,
        "reason": "tx_search.c ml_predict_intra_tx_depth_prune (speed 6): log1pf of the block's source variance, "
                  "normalised and scored by a float network whose score is compared with two thresholds; one "
                  "unit in the last place moves the feature by 6e-8 relative and the score by as little, so a "
                  "prune decision can differ only for a score within that distance of a threshold",
    },
    "log-sub-block-variance": {
        "tolerance": 1,
        "reason": "partition_search.c log_sub_block_var (speed 6, av1_rd_pick_partition): log1p in double of a 4x4 "
                  "variance over 16; its minimum and maximum over a block meet the thresholds 0.272, 2, 3, 4 and 8 "
                  "and give the superblock's rdmult modifier as (int)(spread * 6), which one unit in the last place "
                  "moves only for a spread within 2e-16 relative of a multiple of 1/6",
    },
    "lapndz": {
        "tolerance": 0,
        "reason": "rd.c av1_model_rd_from_var_lapndz, reached at speed 9 through nonrd_opt.c av1_model_rd_for_sb_uv: "
                  "integer arithmetic over its q10 tables, so the port must be equal",
    },
}

RD_MATH_UNREACHED = {
    "rd.c compute_rd_thresh_factor pow": "rd->threshes are read only by inter mode pruning (rdopt.c, nonrd_pickmode.c "
                                         "inter search, nonrd_opt.c av1_estimate_intra_mode called from it)",
    "rd.c av1_get_deltaq_offset sqrt": "delta-q is off (spec 6.3)",
    "intra_mode_search.c compute_avg_log_variance log1p": "intra_rd_variance_factor returns 1 before it when "
                                                          "INTRA_RD_VAR_THRESH(speed) = 1 - 0.25 * speed is not "
                                                          "positive, so from speed 4",
    "model_rd.h model_rd_with_curvfit log2": "model_based_prune_tx_search_level is 0 at speeds 6 and 9; speed 9's "
                                             "nonrd intra search codes luma with av1_block_yrd, and its other callers "
                                             "are inter",
    "ml.c av1_nn_softmax expf": "av1_ml_prune_4_partition takes the integer-score model at "
                                "ml_4_partition_search_level_index 3; the other callers (rect, max-partition and "
                                "simple-motion pruning) are inter only",
    "ml.c nn_sigmoid expf": "no network the intra paths run has a sigmoid layer",
    "partition_strategy.c av1_ml_predict_breakout log1pf, log": "prune_partitions_after_none runs it only when the "
                                                                "frame is not intra-only",
    "partition_strategy.c simple-motion, early-term and max-min features log1pf": "inter only (frame_is_intra_only "
                                                                                  "excludes them)",
    "partition_search.c ml_predict_var_partitioning, store_partition_data log1pf, sqrtf": "ML_BASED_PARTITION only",
    "partition_search.c calc_do_split_flag sqrt": "try_merge, off at speed 9 (nonrd_check_partition_merge_mode 0)",
    "tx_search.c get_blk_var_dev sqrtf": "prune_tx_split_no_split, off (prune_tx_size_level 0)",
    "tx_search.c get_dev sqrtf (get_mean_dev_features)": "reached, but sqrtf is IEEE-exact: Av1Math.Sqrt",
    "rdopt.c get_horver_correlation sqrtf, av1_inter_mode_data_fit sqrt": "prune_tx_2D and inter mode data: inter "
                                                                          "only",
    "encodeframe.c populate_thresh_to_force_zeromv_skip sqrt": "real-time inter only",
    "encodeframe_utils.c, encoder_utils.c log, exp, pow, sqrt": "TPL, SSIM tuning and delta-q objective: off",
    "allintra_vis.c log, exp, pow, sqrt, log2": "perceptual and user-rating delta-q and variance boost: delta-q off",
    "ratectrl.c, rc_utils.h sqrt": "real-time and multi-frame rate control, not end-usage Q all-intra",
    "aom_dsp/entenc.c OD_LOG2": "compiled only under OD_MEASURE_EC_OVERHEAD",
    "encoder.c, aom_dsp psnr.c pow, log10": "statistics only, never a coding decision",
}

KERNEL_SITES = {"rd-math": RD_MATH_SITES}


def header_records(corpus):
    """The av1-headers vectors: av1_headers.py's record of each case of a conformance corpus directory."""
    with open(os.path.join(corpus, "cases.json"), encoding="utf-8") as f:
        cases = json.load(f)["cases"]
    out = []
    for case in cases:
        path = os.path.join(corpus, case["file"])
        with open(path, "rb") as f:
            digest = hashlib.sha256(f.read()).hexdigest()
        if digest != case["sha256"]:
            raise VectorError(f"{path} does not have the SHA-256 cases.json gives (an LFS pointer? git lfs pull)")
        entry = {"id": case["id"], "sha256": case["sha256"]}
        try:
            entry["record"] = av1_headers.read_record(path)
        except (av1_headers.HeaderError, KeyError, IndexError, struct.error) as error:
            entry["error"] = str(error)
        out.append(entry)
    return {"kernel": HEADER_KERNEL, "source": HEADER_SOURCE, "cases": out}


def render(vectors):
    headers = vectors["kernel"] == HEADER_KERNEL
    lines = [json.dumps(case, separators=(", ", ": "), sort_keys=headers) for case in vectors["cases"]]
    if headers:
        head = {"kernel": vectors["kernel"], "source": vectors["source"]}
    else:
        head = {"kernel": vectors["kernel"], "libaom": vectors["libaom"]}
    if vectors["kernel"] in KERNEL_SITES:
        head["sites"] = {name: {"tolerance": site["tolerance"]} for name, site in KERNEL_SITES[vectors["kernel"]].items()}
    return json.dumps(head)[:-1] + ', "cases": [\n' + ",\n".join(lines) + "\n]}\n"


def generate(kernel, out_dir, pins=None, corpus=HEADER_CORPUS):
    """Runs one kernel and writes its file; returns the path."""
    if kernel == HEADER_KERNEL:
        return write(kernel, header_records(corpus), out_dir)
    pins = pins or avif_build.load_pins()
    problems = avif_build.check(pins)
    if problems:
        raise VectorError("; ".join(problems) + " (run python3 tools/conformance/avif_build.py)")
    result = subprocess.run([avif_build.tool_path("av1_vectors", pins), kernel], capture_output=True, text=True,
                            timeout=TIMEOUT_SECONDS)
    if result.returncode != 0:
        raise VectorError(f"av1_vectors {kernel} exited {result.returncode}: {result.stderr.strip()}")
    vectors = json.loads(result.stdout)
    if vectors.get("kernel") != kernel:
        raise VectorError(f"av1_vectors printed kernel {vectors.get('kernel')!r} for {kernel!r}")
    if vectors.get("libaom") != pins["libaom"]["version"]:
        raise VectorError(f"av1_vectors reports libaom {vectors.get('libaom')!r}, not the pinned "
                          f"{pins['libaom']['version']}")
    if kernel in KERNEL_SITES:
        printed = {case["in"]["site"] for case in vectors["cases"]}
        if printed != set(KERNEL_SITES[kernel]):
            raise VectorError(f"av1_vectors {kernel} printed sites {sorted(printed)}, the site table names "
                              f"{sorted(KERNEL_SITES[kernel])}")
    return write(kernel, vectors, out_dir)


def write(kernel, vectors, out_dir):
    text = render(vectors)
    if len(text.encode()) > MAX_BYTES:
        raise VectorError(f"{kernel}.json would be {len(text.encode())} bytes, above {MAX_BYTES}")
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, f"{kernel}.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    return path


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("kernels", nargs="+")
    parser.add_argument("--out", default=DEFAULT_OUT)
    args = parser.parse_args(argv)
    try:
        for kernel in args.kernels:
            print(generate(kernel, args.out))
    except (VectorError, subprocess.TimeoutExpired, json.JSONDecodeError) as error:
        print(f"av1_vectors: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
