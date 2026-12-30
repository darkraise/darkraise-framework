"""The capture inputs both the workflow's validation step and tools/ci-capture.sh judge, as (captures, captures_args).

A wrapper's argv for an ACCEPTED or REJECTED pair is the captures_args tokens split on spaces, then the captures parts
split on commas (or --showcase or --browser). WORKFLOW_REJECTED holds pairs that argv cannot express, so only the workflow sees them.
"""

ACCEPTED = [
    ("Card", ""),
    ("Image Editor: Surfaces", ""),
    ("Lists & Tables", ""),
    ("12", ""),
    ("Card,Button Group,12", ""),
    ("--showcase", ""),
    ("--browser", ""),
    ("Card", "--preset flat"),
    ("Card", "--density compact"),
    ("Card", "--state dialog-ImageSize"),
    ("Card", "--size 1400x900"),
    ("Card", "--size 1400x900 --state open,closed --density compact,comfortable,spacious --preset default,flat"),
    ("Card", "--preset default,flat"),
    ("Card", "--density compact,comfortable,spacious"),
    ("Card", "--state open,closed.2"),
]

REJECTED = [
    ("Card,,Button", ""),
    ("-x", ""),
    ("Card,-x", ""),
    ("Ca\trd", ""),
    ("Cárd", ""),
    ("Card\n::warning::x", ""),
    ("--showcase", "--preset flat"),
    ("--browser", "--size 1x1"),
    ("Card", "--mode dark"),
    ("Card", "--preset glass"),
    ("Card", "--density compat"),
    ("Card", "--state -x"),
    ("Card", "--size 12345x10"),
    ("Card", "--size 10x"),
    ("Card", "--preset flat --preset default"),
    ("Card", "--preset"),
]

WORKFLOW_REJECTED = [
    ("Card", "--state a b"),
]
