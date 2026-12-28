import assert from "node:assert/strict";
import {createHash} from "node:crypto";
import {mkdir, mkdtemp, readFile, rm, writeFile} from "node:fs/promises";
import {tmpdir} from "node:os";
import {join} from "node:path";
import {test} from "node:test";

import {
    applyVersion,
    createChecksums,
    releaseVersion,
    upload,
    uploadEndpoint,
} from "./apiv3-build.mjs";
import {buildFiles, parsePlan, signatureFiles} from "./apiv3-plan.mjs";

const targets = Object.entries({
    windows: "portable",
    linux: "tar-gz",
    macos: "macos-app",
}).flatMap(([platform, packageFormat]) =>
    ["x64", "arm64"].map((arch) => ({platform, packageFormat, arch})),
);

function fullPlan(channel, options = {}) {
    return parsePlan(
        channel,
        JSON.stringify({
            targets,
            attempt: 1,
            github: channel !== "nightly",
            repositories: [],
            sparkle: false,
            ...options,
        }),
    );
}

const commit = "0123456789abcdef0123456789abcdef01234567";

const plan = {
    APIV3_AUTOMATION_URL: "https://api.example/api/v3/automation/",
    PLAN_ID: "1d712764-9704-491d-adf0-c78ae2608cab",
    PLAN_SHA256: "a".repeat(64),
    CHANNEL: "nightly",
    VERSION: "3.0.1-nightly.0123456789ab",
    VERSION_CODE: "532",
    EXPECTED_SHA: commit,
    GITHUB_SHA: commit,
    ACTIONS_ID_TOKEN_REQUEST_URL: "https://oidc.example/token?api-version=2",
    ACTIONS_ID_TOKEN_REQUEST_TOKEN: "runner",
};

test("nightly uses the stable baseline supplied by APIv3 and uses the first 12 SHA characters verbatim", async (t) => {
    const path = await mkdtemp(join(tmpdir(), "apiv3-build-"));

    t.after(() => rm(path, {recursive: true, force: true}));

    await mkdir(join(path, "Resources"));

    const metadata = join(path, "Resources", "metadata.json");
    const csproj = join(path, "PCL.Launcher.csproj");
    const source = {
        upstream: "2.1.1",
        base: "3.0.0",
        code: 531,
        suffix: "beta.9",
    };

    await writeFile(metadata, JSON.stringify({version: source}));
    await writeFile(
        csproj,
        ["Version", "AssemblyVersion", "FileVersion", "InformationalVersion"]
            .map((name) => `<${name}>3.0.0.0</${name}>`)
            .join("\n"),
    );

    for (const mismatch of [
        {VERSION: "3.0.1-nightly.532"},
        {VERSION: "3.0.1-nightly.0123456789ac"},
        {VERSION: "3.0.1-nightly.g0123456789ab"},
        {GITHUB_SHA: `${commit.slice(0, -1)}8`},
        {EXPECTED_SHA: "a".repeat(40)},
    ]) {
        await assert.rejects(applyVersion({...plan, ...mismatch}, path));
    }

    assert.deepEqual(JSON.parse(await readFile(metadata)).version, source);

    await applyVersion(plan, path);

    assert.deepEqual(JSON.parse(await readFile(metadata)).version, {
        ...source,
        base: "3.0.1",
        code: 532,
        suffix: "nightly.0123456789ab",
        releaseId: plan.PLAN_ID,
    });

    const properties = await readFile(csproj, "utf8");

    assert.match(properties, /<AssemblyVersion>3\.0\.1\.0<\/AssemblyVersion>/);
    assert.match(properties, /<FileVersion>3\.0\.1\.0<\/FileVersion>/);
    assert.ok(properties.includes(`<InformationalVersion>${plan.VERSION}</InformationalVersion>`));
    assert.ok(properties.includes(`<PackageVersion>${plan.VERSION}</PackageVersion>`));

    const next = `012345678901${"a".repeat(28)}`;
    const VERSION = "3.0.1-nightly.012345678901";

    await applyVersion({...plan, GITHUB_SHA: next, EXPECTED_SHA: next, VERSION}, path);

    assert.deepEqual(JSON.parse(await readFile(metadata)).version, {
        ...source,
        base: "3.0.1",
        code: 532,
        suffix: "nightly.012345678901",
        releaseId: plan.PLAN_ID,
    });

    const numeric = await readFile(csproj, "utf8");

    assert.ok(numeric.includes(`<Version>${VERSION}</Version>`));
    assert.ok(numeric.includes(`<InformationalVersion>${VERSION}</InformationalVersion>`));
    assert.ok(numeric.includes("<PackageVersion>3.0.1-nightly-012345678901</PackageVersion>"));
});

test("manual releases can set a new version and code", async (t) => {
    const path = await mkdtemp(join(tmpdir(), "apiv3-release-"));

    t.after(() => rm(path, {recursive: true, force: true}));

    await mkdir(join(path, "Resources"));

    const metadata = join(path, "Resources", "metadata.json");
    const csproj = join(path, "PCL.Launcher.csproj");

    await writeFile(
        metadata,
        JSON.stringify({
            version: {
                upstream: "2.1.1",
                code: 1,
            },
        }),
    );

    await writeFile(
        csproj,
        ["Version", "AssemblyVersion", "FileVersion", "InformationalVersion"]
            .map((name) => `<${name}>2.2.2</${name}>`)
            .join("\n"),
    );

    for (const [CHANNEL, VERSION, VERSION_CODE, suffix] of [
        ["beta", "3.0.2-beta.3", "533", "beta.3"],
        ["stable", "3.0.2", "534", ""],
    ]) {
        await applyVersion({CHANNEL, VERSION, VERSION_CODE}, path);

        assert.deepEqual(JSON.parse(await readFile(metadata)).version, {
            upstream: "2.1.1",
            base: "3.0.2",
            suffix,
            code: Number(VERSION_CODE),
        });

        const properties = await readFile(csproj, "utf8");

        assert.ok(properties.includes(`<Version>${VERSION}</Version>`));
        assert.match(properties, /<AssemblyVersion>3\.0\.2\.0<\/AssemblyVersion>/);
    }

    for (const VERSION of ["1.2.3", "1.2.3-beta", "01.2.3-beta.1", "1.2.3-beta.01", plan.VERSION]) {
        assert.throws(() => releaseVersion({...plan, CHANNEL: "beta", VERSION}));
    }

    for (const VERSION_CODE of ["0", "-1", "2.1", "2147483648"]) {
        assert.throws(() => releaseVersion({...plan, VERSION_CODE}));
    }
});

test("only GitHub release archives get published and signed alongside checksums", () => {
    for (const channel of ["stable", "beta", "nightly"]) {
        const spec = fullPlan(channel);
        const files = spec.matrix.flatMap(({rid}) => buildFiles(channel, rid, spec));
        const prefix = channel === "stable" ? "PCL2_CE_Release_" : "PCL2_CE_Beta_";

        const direct = ["x64", "ARM64"].flatMap((cpu) => [
            `${prefix}windows_${cpu}.exe`,
            `${prefix}macos_${cpu}.zip`,
            `${prefix}linux_${cpu}.tar.gz`,
        ]);

        assert.deepEqual(
            files
                .filter((file) => file.target)
                .map((file) => file.name)
                .sort(),
            direct.sort(),
        );

        if (channel === "nightly") {
            assert.ok(files.every((file) => file.target && !file.publish));
            assert.throws(() => signatureFiles(channel, spec));
            continue;
        }

        const archives = [
            "windows_x64.zip",
            "windows_ARM64.zip",
            "macos_x64.dmg",
            "macos_ARM64.dmg",
            "linux_x64.tar.gz",
            "linux_ARM64.tar.gz",
            "linux_x64_amd64.deb",
            "linux_ARM64_arm64.deb",
            "linux_x64_x86_64.rpm",
            "linux_ARM64_aarch64.rpm",
        ].map((name) => prefix + name);

        assert.deepEqual(
            files
                .filter((file) => file.publish)
                .map((file) => file.name)
                .sort(),
            archives.sort(),
        );

        const checksums = ["SHA256SUMS", "SHA256SUMS.launcher"];
        const signatures = [...archives, ...checksums].map((name) => `${name}.sigstore.json`);

        assert.deepEqual(
            signatureFiles(channel, spec)
                .map((file) => file.name)
                .sort(),
            [...checksums, ...signatures].sort(),
        );
    }
});

test("only selected targets are built and signed, including a Windows-only release", async (t) => {
    const spec = fullPlan("stable", {
        targets: [targets[1]],
        attempt: 2,
    });

    assert.deepEqual(spec.matrix, [
        {
            target: "windows_ARM64",
            rid: "win-arm64",
            runner: "windows-latest",
            platform: "ARM64",
        },
    ]);

    assert.throws(() => buildFiles("stable", "linux-x64", spec));

    const archives = buildFiles("stable", "win-arm64", spec);
    const zip = "PCL2_CE_Release_windows_ARM64.zip";

    assert.deepEqual(
        archives.filter((file) => file.publish).map((file) => file.name),
        [zip],
    );

    const files = signatureFiles("stable", spec);

    assert.equal(files.length, 5);
    assert.ok(files.some((file) => file.name === `${zip}.sigstore.json`));

    const folder = await mkdtemp(join(tmpdir(), "apiv3-checksum-"));

    t.after(() => rm(folder, {force: true, recursive: true}));

    const env = {
        GITHUB_OUTPUT: join(folder, "output"),
        CHANNEL: "stable",
    };

    const hash = createHash("sha256").update("abc").digest("hex");

    await writeFile(join(folder, "win-arm64.sha256"), `${hash}  win-arm64/PCL.Launcher.exe
`);

    await assert.rejects(createChecksums(env, spec, folder), /ENOENT/);

    await writeFile(join(folder, zip), "abc");
    await writeFile(join(folder, "other.zip"), "unexpected archive");

    await createChecksums(env, spec, folder);

    assert.equal(await readFile(join(folder, "SHA256SUMS"), "utf8"), `${hash}  ${zip}
`);

    const output = await readFile(env.GITHUB_OUTPUT, "utf8");

    assert.ok(output.includes(zip));
    assert.ok(!output.includes("other.zip"));
});

test("Linux packages can be distributed independently of GitHub", () => {
    for (const channel of ["stable", "nightly"]) {
        const spec = fullPlan(channel, {
            github: false,
            repositories: ["apt"],
        });

        const files = buildFiles(channel, "linux-arm64", spec);

        assert.equal(files.length, 2);
        assert.equal(files[0].target.packageFormat, "tar-gz");
        assert.equal(files[1].arch, "arm64");
        assert.equal(files[1].repository, "apt");
        assert.match(files[1].name, /_arm64\.deb$/);
        assert.ok(files.every((file) => !file.publish));
        assert.throws(() => signatureFiles(channel, spec));
    }

    const spec = fullPlan("beta", {
        repositories: ["rpm", "apt"],
    });

    const files = buildFiles("beta", "linux-x64", spec);

    assert.deepEqual(
        files.map((file) => file.repository),
        [undefined, "apt", "rpm"],
    );

    assert.ok(files.every((file) => file.publish));
    assert.equal(files[2].arch, "x64");
    assert.match(files[2].name, /_x86_64\.rpm$/);
});

test("Sparkle uses one build version for both direct archives and never signs the DMG", () => {
    for (const channel of ["nightly", "stable"]) {
        const spec = fullPlan(channel, {
            sparkle: true,
            macBuildNumber: 10009,
        });

        const files = spec.matrix.flatMap((job) => buildFiles(channel, job.rid, spec));
        const selected = files.filter((file) => file.sparkle);
        const installers = files.filter((file) => file.installerFor);
        assert.equal(installers.length, 2);
        for (const archive of selected) {
            const image = installers.find((file) => file.installerFor === archive.name);
            assert.equal(image.name, archive.name.replace(/\.zip$/, ".dmg"));
            assert.equal(image.publish, true);
            assert.equal(image.sparkle, undefined);
        }

        assert.deepEqual(
            selected.map((file) => file.arch),
            ["x64", "arm64"],
        );

        assert.ok(
            selected.every(
                (file) =>
                    file.sparkleVersion === "10009"
                    && file.target?.format === "zip"
                    && file.target.platform === "macos"
                    && !file.publish,
            ),
        );
    }
});

test("invalid or incomplete plans fail before build", () => {
    for (const invalid of [
        {targets: []},
        {targets: [targets[1], targets[1]]},
        {targets: [{...targets[0], packageFormat: "rpm"}]},
        {targets: [{...targets[1], arch: "arm"}]},
        {targets: [targets[1]], repositories: ["rpm"]},
        {repositories: ["apt", "apt"]},
        {repositories: ["unknown"]},
        {attempt: 0},
        {sparkle: true},
        {github: true},
    ]) {
        assert.throws(() => fullPlan("nightly", invalid));
    }
});

test("OIDC audience authenticates the precise metadata and bytes sent to the plan", async (t) => {
    const path = new URL(import.meta.url);
    const bytes = await readFile(path);
    const digest = (payload) => createHash("sha256").update(payload).digest("hex");
    const calls = [];

    t.mock.method(globalThis, "fetch", async (url, options) => {
        calls.push({url, options});

        if (!options.body) {
            return Response.json({value: "oidc"});
        }

        return new Response(null, {status: 204});
    });

    const [file] = buildFiles("nightly", "win-arm64", fullPlan("nightly"));

    await upload(plan, [{...file, path}]);

    const [auth, put] = calls;

    assert.equal(calls.length, 2);
    assert.equal(auth.options.redirect, "manual");
    assert.equal(auth.options.headers.Authorization, "Bearer runner");
    assert.equal(put.url.href, `https://api.example/api/v3/automation/plans/${plan.PLAN_ID}/files`);
    assert.equal(put.options.method, "PUT");
    assert.equal(put.options.redirect, "manual");
    assert.equal(put.options.headers.Authorization, "Bearer oidc");
    assert.equal(put.options.headers["Content-Length"], String(bytes.length));

    const received = [];

    for await (const chunk of put.options.body) {
        received.push(chunk);
    }

    assert.deepEqual(Buffer.concat(received), bytes);

    const encoded = put.options.headers["X-Artifact-Metadata"];

    assert.match(encoded, /^[\w-]+$/);

    const raw = Buffer.from(encoded, "base64url");

    assert.deepEqual(JSON.parse(raw), {
        name: "PCL2_CE_Beta_windows_ARM64.exe",
        bytes: bytes.length,
        sha256: digest(bytes),
        publish: false,
        target: {
            platform: "windows",
            arch: "arm64",
            packageFormat: "portable",
            format: "single_file",
        },
    });

    assert.equal(
        auth.url.searchParams.get("audience"),
        `apiv3:v1:${plan.PLAN_ID}:${plan.PLAN_SHA256}:${digest(raw)}`,
    );

    for (const APIV3_AUTOMATION_URL of [
        "http://api.example",
        "https://api.example?redirect",
        "https://user@api.example",
    ]) {
        assert.throws(() => uploadEndpoint({...plan, APIV3_AUTOMATION_URL}));
    }
});

test("dispatch recovery can outlast the normal upload retry budget", async (t) => {
    const tokens = [];

    t.mock.method(globalThis, "fetch", async (_url, options) => {
        if (!options.body) {
            return Response.json({value: `token-${tokens.length}`});
        }

        tokens.push(options.headers.Authorization);

        await new Response(options.body).arrayBuffer();

        return tokens.length < 4
            ? Response.json({code: "RUN_RECOVERY_PENDING"}, {status: 503})
            : Response.json({ok: true});
    });

    const [file] = buildFiles("beta", "linux-x64", fullPlan("beta"));

    await upload({...plan, CHANNEL: "beta"}, [{...file, path: new URL(import.meta.url)}]);

    assert.deepEqual(tokens, [
        "Bearer token-0",
        "Bearer token-1",
        "Bearer token-2",
        "Bearer token-3",
    ]);
});

test("uploads retry temporary failures with fresh credentials and stop on redirect", async (t) => {
    const requests = [];
    let token = 0;

    t.mock.method(globalThis, "fetch", async (_url, options) => {
        if (!options.body) {
            return Response.json({value: `oidc-${++token}`});
        }

        requests.push(options.headers);

        await new Response(options.body).arrayBuffer();

        return new Response(null, {
            status: requests.length === 1 ? 503 : 307,
        });
    });

    const [file] = buildFiles("beta", "linux-x64", fullPlan("beta"));

    await assert.rejects(
        upload({...plan, CHANNEL: "beta"}, [{...file, path: new URL(import.meta.url)}]),
        /307/,
    );

    assert.equal(requests.length, 2);
    assert.equal(requests[0]["X-Artifact-Metadata"], requests[1]["X-Artifact-Metadata"]);
    assert.notEqual(requests[0].Authorization, requests[1].Authorization);
});
