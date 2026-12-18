"""Temporary Container Apps Job for --delete-accounts-by-operator (docs/admin.md, "Operator cleanup of abandoned accounts").

  set JUPLE_JOB_IMAGE=<registry>/juple-api@sha256:<digest of a build whose migrations are all applied to PROD>
  python run.py create
  python run.py run dry-run --operator <Owner Juple ID> --ids <ID,ID>
  python run.py run execute --operator <Owner Juple ID> --ids <ID,ID> --execute --confirm-hash <hash of the dry run>
  python run.py delete
"""
import json, os, shutil, subprocess, sys, tempfile, time

SUB = "37402353-9fc3-4fd7-bc9a-d5d2197b6b6b"; RG = "rg-juple-prod"; JOB = "caj-juple-account-cleanup-prod"
ID = f"/subscriptions/{SUB}/resourcegroups/{RG}/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-juple-prod"
ENV = f"/subscriptions/{SUB}/resourceGroups/{RG}/providers/Microsoft.App/managedEnvironments/cae-juple-prod"
IMAGE = os.environ.get("JUPLE_JOB_IMAGE", "")
JOBID = f"/subscriptions/{SUB}/resourceGroups/{RG}/providers/Microsoft.App/jobs/{JOB}"; API = "api-version=2024-03-01"
APP = f"https://management.azure.com/subscriptions/{SUB}/resourceGroups/{RG}/providers/Microsoft.App/containerApps/ca-juple-api-prod?{API}"
az = shutil.which("az")
FLAG = "--delete-accounts-by-operator"


def rest(method, url, body=None, resource=None):
    a = [az, "rest", "--method", method, "--url", url] + (["--resource", resource] if resource else [])
    p = os.path.join(tempfile.gettempdir(), "juple-account-cleanup-body.json")
    if body is not None:
        open(p, "w").write(json.dumps(body)); a += ["--body", "@" + p]
    r = subprocess.run(a, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if body is not None and os.path.exists(p):
        os.remove(p)
    if r.returncode:
        raise RuntimeError(r.stderr[-800:])
    return json.loads(r.stdout) if r.stdout.strip() else None


def container(args):
    # The API's own settings, so the deletion runs exactly as the API's would (secrets stay Key Vault references).
    app = rest("get", APP)["properties"]
    env = app["template"]["containers"][0]["env"]
    return {"name": "cleanup", "image": IMAGE, "args": args, "resources": {"cpu": 0.5, "memory": "1Gi"}, "env": env}, app


def create():
    if "@sha256:" not in IMAGE:
        sys.exit("JUPLE_JOB_IMAGE must be the image by digest")
    c, app = container([FLAG])
    secrets = [{"name": s["name"], "keyVaultUrl": s["keyVaultUrl"], "identity": s["identity"]} for s in app["configuration"]["secrets"]]
    rest("put", f"https://management.azure.com{JOBID}?{API}", {"location": "koreacentral", "tags": {"purpose": "operator-account-cleanup"},
        "identity": {"type": "UserAssigned", "userAssignedIdentities": {ID: {}}},
        "properties": {"environmentId": ENV, "workloadProfileName": "Consumption",
            "configuration": {"triggerType": "Manual", "replicaTimeout": 1800, "replicaRetryLimit": 0,
                "manualTriggerConfig": {"parallelism": 1, "replicaCompletionCount": 1},
                "registries": [{"server": "acrjupleprody5v2isrk3zbwu.azurecr.io", "identity": ID}], "secrets": secrets},
            "template": {"containers": [c]}}})


def run(label, extra):
    c, _ = container([FLAG, *extra])
    c["image"] = rest("get", f"https://management.azure.com{JOBID}?{API}")["properties"]["template"]["containers"][0]["image"]
    name = rest("post", f"https://management.azure.com{JOBID}/start?{API}", {"containers": [c]})["name"]
    while True:
        s = rest("get", f"https://management.azure.com{JOBID}/executions/{name}?{API}")["properties"]["status"]
        if s not in ("Running", "Processing", "Unknown", "Pending"):
            break
        time.sleep(10)
    q = f"ContainerAppConsoleLogs_CL | where TimeGenerated > ago(3h) and ContainerGroupName_s startswith '{name}' | order by TimeGenerated asc | project Log_s"
    seen = None; lines = []; logs = []
    for _ in range(40):
        r = rest("post", "https://api.loganalytics.io/v1/workspaces/79e011d7-f51b-47b4-ad09-06ab7faf6300/query", {"query": q}, "https://api.loganalytics.io")
        logs = [row[0] for row in r["tables"][0]["rows"]]
        lines = [x for x in logs if x.startswith("delete.")]
        if any(x.startswith(("delete.outcome", "delete.stop")) for x in lines) and lines == seen:
            break
        seen = lines; time.sleep(15)
    if not lines:
        lines = [x[:300] for x in logs if "Exception" in x or x.startswith(("fail:", "crit:"))][:15]
    out = [f"== {label} | {name} | {s} | {' '.join(extra)}"] + ["   " + x for x in lines]
    open(os.path.join(os.getcwd(), "runs.log"), "a", encoding="utf-8").write("\n".join(out) + "\n"); print("\n".join(out))


if __name__ == "__main__":
    if sys.argv[1] == "create":
        create(); print("created")
    elif sys.argv[1] == "delete":
        rest("delete", f"https://management.azure.com{JOBID}?{API}"); print("delete requested")
    else:
        run(sys.argv[2], sys.argv[3:])
