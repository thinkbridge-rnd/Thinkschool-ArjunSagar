#!/usr/bin/env python3
"""Checks that the benchmark does not cover: real Redis invalidation, a second instance, Redis not answering, and the default settings.

usage: review-checks.py   (needs docker, htpasswd and the Release build of QuotesApi)
Uses a temporary SQLite file and one Redis container of its own, and removes only those.
"""
import json, os, pathlib, secrets, shutil, struct, subprocess, sys, tempfile, time, urllib.error, urllib.request

APP = pathlib.Path(__file__).resolve().parents[2] / "QuotesApi"
REDIS = "quotes-day21-review-redis"
WORK = pathlib.Path(tempfile.mkdtemp())
EMAIL, PASSWORD, REDIS_PASSWORD = "review@example.com", secrets.token_hex(16), secrets.token_hex(16)
JWT_KEY = __import__("base64").b64encode(secrets.token_bytes(32)).decode()
apis = []


def run(*args, **kw):
    return subprocess.run(args, check=True, capture_output=True, **kw)


def redis(*args, raw=False):
    out = run("docker", "exec", "-e", f"REDISCLI_AUTH={REDIS_PASSWORD}", REDIS, "redis-cli", *args).stdout
    return out if raw else out.decode().strip()


def call(base, path, method="GET", body=None, token=None):
    request = urllib.request.Request(base + path, method=method, data=None if body is None else json.dumps(body).encode())
    request.add_header("Content-Type", "application/json")
    if token:
        request.add_header("Authorization", f"Bearer {token}")
    started = time.perf_counter()
    try:
        with urllib.request.urlopen(request, timeout=20) as response:
            status, text = response.status, response.read()
    except urllib.error.HTTPError as error:
        status, text = error.code, error.read()
    return status, json.loads(text) if text else None, time.perf_counter() - started


def texts(base, size):
    return [q["text"] for q in call(base, f"/api/quotes?page=1&size={size}")[1]]


def start(port, cache):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("Cache__", "ConnectionStrings__", "ASPNETCORE_"))}
    env |= {"ASPNETCORE_ENVIRONMENT": "Testing", "ConnectionStrings__DefaultConnection": f"Data Source={WORK}/quotes.db",
            "Jwt__SigningKey": JWT_KEY, "Demo__Email": EMAIL, "Demo__PasswordHash": HASH, "Serilog__MinimumLevel__Default": "Warning"}
    if cache:
        env |= {"Cache__Enabled": "true", "ConnectionStrings__Redis": f"127.0.0.1:6391,password={REDIS_PASSWORD}"}
    base, log = f"http://127.0.0.1:{port}", open(WORK / f"{port}.log", "ab")
    apis.append(subprocess.Popen(["dotnet", "bin/Release/net10.0/QuotesApi.dll", "--urls", base], cwd=APP, env=env, stdout=log, stderr=log))
    for _ in range(120):
        try:
            urllib.request.urlopen(base + "/health", timeout=1)
            return base
        except OSError:
            if apis[-1].poll() is not None:
                break
            time.sleep(0.25)
    sys.exit("API did not start: " + (WORK / f"{port}.log").read_text()[-1500:])


def stop(process):
    process.terminate()
    process.wait(20)


if subprocess.run(["docker", "inspect", REDIS], capture_output=True).returncode == 0:
    sys.exit(f"container {REDIS} already exists; not touching it")
HASH = run("htpasswd", "-nbBC", "11", "x", PASSWORD).stdout.decode().strip().split(":", 1)[1]
try:
    print("== 1. Default settings, no Redis connection configured and no Redis running")
    off = start(5231, cache=False)
    status, body, _ = call(off, "/api/quotes?page=1&size=10")
    print(f"GET /api/quotes: HTTP {status}, {len(body)} quotes; 'redis' in the API log: {'redis' in (WORK / '5231.log').read_text().lower()}")
    stop(apis.pop())

    run("docker", "run", "-d", "--name", REDIS, "-p", "127.0.0.1:6391:6379", "redis:7-alpine", "redis-server", "--save", "", "--requirepass", REDIS_PASSWORD)
    time.sleep(1)
    a = start(5231, cache=True)
    token = call(a, "/api/auth/login", "POST", {"email": EMAIL, "password": PASSWORD})[1]["access_token"]

    print("== 2. Invalidation through real Redis, one instance")
    tag_key = "quotes-api:__MSFT_HCT__quotes"

    def tag_time():
        raw = redis("--raw", "HGET", tag_key, "data", raw=True)
        return struct.unpack("<q", raw[:8])[0] if len(raw) >= 8 else 0

    def after(change, expect):
        previous = tag_time()
        change()
        deadline = time.time() + 5
        while not expect(texts(a, 100)) and time.time() < deadline:
            time.sleep(0.05)
        print(f"  list correct afterwards: {expect(texts(a, 100))}; tag timestamp in Redis advanced: {tag_time() > previous}")

    texts(a, 100)
    created = []
    print("create:")
    after(lambda: created.append(call(a, "/api/quotes", "POST", {"author": "Ada", "text": "created"}, token)[1]["id"]), lambda t: "created" in t)
    print("delete:")
    after(lambda: call(a, f"/api/quotes/{created[0]}", "DELETE", token=token), lambda t: "created" not in t)
    print("import (saved by the background worker):")
    after(lambda: call(a, "/api/quotes/import", "POST", {"quotes": [{"author": "Ada", "text": "imported"}]}, token), lambda t: "imported" in t)
    time.sleep(0.2)
    print("Redis keys:", sorted(redis("--scan").split()))

    print("== 3. A second instance (B) is not told about a write on A")
    b = start(5232, cache=True)
    for size in (90, 91):
        texts(a, size), texts(b, size)
    wrote = time.time()
    call(a, "/api/quotes", "POST", {"author": "Ada", "text": "second instance"}, token)
    print(f"A right after the write: {'new' if 'second instance' in texts(a, 90) else 'OLD'} list")  # this also rewrites size=90 in Redis
    waiting = {90: "A has read this page since, so Redis holds the new one", 91: "nobody has read this page since"}
    print("B right after the write:", {size: "new" if "second instance" in texts(b, size) else "OLD" for size in waiting})
    while waiting and time.time() - wrote < 75:
        for size in list(waiting):
            if "second instance" in texts(b, size):
                print(f"  B shows the new list after {time.time() - wrote:.0f} s ({waiting.pop(size)})")
        time.sleep(0.5)
    if waiting:
        print("  still old after 75 s:", waiting)
    stop(apis.pop())

    print("== 4. Redis stops answering: three uncached pages in a row, 5 rounds")
    page = 1000
    for number in range(1, 6):
        run("docker", "pause", REDIS)
        times = []
        for _ in range(3):
            page += 1
            status, _, seconds = call(a, f"/api/quotes?page={page}&size=1")
            times.append(f"HTTP {status} {seconds:.3f}s")
        run("docker", "unpause", REDIS)
        print(f"round {number}:", ", ".join(times))
        time.sleep(3)
    print("distinct Redis errors in the API log:")
    seen = {}
    for line in (WORK / "5231.log").read_text().splitlines():
        for part in line.split("\\n") if line.startswith("{") else [line]:
            if "Redis" in part and "Exception:" in part:
                text = part[part.index("StackExchange") if "StackExchange" in part else 0:]
                key = text.split(",")[0].split("(")[0][:160]
                seen[key] = seen.get(key, 0) + 1
    for key, count in seen.items():
        print(f"  {count}x {key}")
    print("  first timeout in full:", next((l[l.index("Timeout"):][:420] for l in (WORK / "5231.log").read_text().splitlines() if "Timeout" in l), "none"))
    print("== done")
finally:
    for process in apis:
        stop(process)
    subprocess.run(["docker", "unpause", REDIS], capture_output=True)
    subprocess.run(["docker", "rm", "-f", "-v", REDIS], capture_output=True)
    shutil.rmtree(WORK)
