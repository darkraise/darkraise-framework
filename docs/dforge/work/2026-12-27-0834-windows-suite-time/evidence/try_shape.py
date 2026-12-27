"""Tries windows_run.shape() on a made-up split of a real run's job: whole, and broken in the ways it must see."""
import copy, json, sys
import windows_run as w
old = w.load(sys.argv[1])[1]
all_steps = [dict(s) for j in old if j["name"] == "windows" for s in j["steps"]]
def part(name, names, conclusion="success"):
    return {"name": name, "conclusion": conclusion, "steps": [dict(s) for s in all_steps if names(s["name"])]}
data = lambda n: any(k in n.lower() for k in ("data", "server", "mysql"))
whole = [part("windows (core)", lambda n: n == "Core tests", "failure"), part("windows (framework)", lambda n: n == "Core tests"),
         part("windows (solution)", lambda n: not data(n), "failure"), part("windows-data (jit)", data), part("windows-data (aot)", data),
         {"name": "windows-agree", "conclusion": "success", "steps": [{"name": "Data runs agree", "conclusion": "success"}]}]
for job in whole[3:5]: job["steps"] = [s for s in job["steps"] if s["name"] != "Data runs agree"]
def broken(change):
    jobs = copy.deepcopy(whole); change(jobs); return jobs
def drop(step):
    def change(jobs):
        for j in jobs: j["steps"] = [s for s in j["steps"] if s["name"] != step]
    return change
cases = {"whole": whole, "agree skipped": broken(lambda j: j[5].update(conclusion="skipped", steps=[])), "agree gone": whole[:5],
         "agree red": broken(lambda j: j[5].update(conclusion="failure")), "sample gone": broken(drop("Data sample (win-x64)")),
         "no-server run gone": broken(drop("Data test app (no server)")), "framework red": broken(lambda j: j[1].update(conclusion="failure"))}
bad = 0
for name, jobs in cases.items():
    found = w.shape(old, jobs); ok = bool(found) != (name == "whole"); bad += not ok
    print("ok  " if ok else "BAD ", name, "->", found)
sys.exit(bool(bad))
