import {createHash} from "node:crypto";
import {createReadStream} from "node:fs";
import {appendFile, readFile, writeFile} from "node:fs/promises";
import {setTimeout as delay} from "node:timers/promises";
import {pathToFileURL} from "node:url";

import {buildFiles, parsePlan, releaseArchives, signatureFiles} from "./apiv3-plan.mjs";

const sha256 = bytes => createHash("sha256").update(bytes).digest("hex");

const configurations = {
    stable: "Release",
    beta: "Beta",
    nightly: "Beta",
};

export function releaseVersion({CHANNEL, VERSION, VERSION_CODE, EXPECTED_SHA, GITHUB_SHA}) {
    const match = /^(\d+\.\d+\.\d+)(?:-((beta|nightly)(?:\.[a-zA-Z0-9-]+)+))?$/.exec(VERSION);

    if (
        !match
        || VERSION.length > 64
        || (match[3] ?? "stable") !== CHANNEL
        || match[1].split(".").some(n => /^0\d/.test(n) || Number(n) >= 65535)
        || (CHANNEL === "beta" && !/^beta\.(?:0|[1-9]\d*)$/.test(match[2]))
    ) {
        throw new Error("Invalid version for the selected channel");
    }

    if (!/^[1-9]\d*$/.test(VERSION_CODE) || Number(VERSION_CODE) > 2147483647) {
        throw new Error("Invalid version code");
    }

    if (
        CHANNEL === "nightly"
        && (
            !/^[a-f0-9]{40}$/.test(EXPECTED_SHA)
            || GITHUB_SHA !== EXPECTED_SHA
            || match[2] !== `nightly.${EXPECTED_SHA.slice(0, 12)}`
        )
    ) {
        throw new Error("Nightly version does not identify the planned commit");
    }

    return {
        base: match[1],
        suffix: match[2] ?? "",
        code: Number(VERSION_CODE),
    };
}

export async function applyVersion(env, launcher = "PCL.Launcher") {
    const version = releaseVersion(env);
    const json = `${launcher}/Resources/metadata.json`;
    const csproj = `${launcher}/PCL.Launcher.csproj`;

    const metadata = JSON.parse(await readFile(json, "utf8"));
    Object.assign(metadata.version, version, {releaseId: env.PLAN_ID});

    let project = await readFile(csproj, "utf8");

    for (const property of [
        "Version",
        "InformationalVersion",
        "AssemblyVersion",
        "FileVersion",
    ]) {
        const value = ["AssemblyVersion", "FileVersion"].includes(property)
            ? `${version.base}.0`
            : env.VERSION;

        const pattern = new RegExp(`<${property}>[^<]*</${property}>`, "g");

        if (project.match(pattern)?.length !== 1) {
            throw new Error(`Expected one ${property} property`);
        }

        project = project.replace(pattern, `<${property}>${value}</${property}>`);
    }

    if (env.CHANNEL === "nightly") {
        const packageVersion = env.VERSION.replace(
            /-nightly\.(0\d{11})$/,
            "-nightly-$1",
        );

        const overrides = {
            PackageVersion: packageVersion,
            IncludeSourceRevisionInInformationalVersion: "false",
        };

        for (const [property, value] of Object.entries(overrides)) {
            const pattern = new RegExp(`<${property}>[^<]*</${property}>`);
            const element = `<${property}>${value}</${property}>`;

            project = pattern.test(project)
                ? project.replace(pattern, element)
                : project.replace(
                    "<InformationalVersion>",
                    `${element}\n        <InformationalVersion>`,
                );
        }
    }

    await writeFile(json, JSON.stringify(metadata, null, 2) + "\n");
    await writeFile(csproj, project);
}

export function uploadEndpoint({APIV3_AUTOMATION_URL, PLAN_ID, PLAN_SHA256, CHANNEL}) {
    if (
        !/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/.test(PLAN_ID)
        || !/^[0-9a-f]{64}$/.test(PLAN_SHA256)
        || !Object.hasOwn(configurations, CHANNEL)
    ) {
        throw new Error("Invalid APIv3 plan");
    }

    if (!URL.canParse(APIV3_AUTOMATION_URL)) {
        throw new Error("Missing or invalid APIV3_AUTOMATION_URL");
    }

    const url = new URL(APIV3_AUTOMATION_URL);

    if (url.protocol !== "https:" || url.username || url.password || /[?#]/.test(url.href)) {
        throw new Error("Expected a clean HTTPS APIv3 endpoint");
    }

    url.pathname = `${url.pathname.replace(/\/+$/, "")}/plans/${PLAN_ID}/files`;

    return url;
}

async function sendFile(env, endpoint, path, raw, bytes) {
    const url = new URL(env.ACTIONS_ID_TOKEN_REQUEST_URL);

    url.searchParams.set(
        "audience",
        `apiv3:v1:${env.PLAN_ID}:${env.PLAN_SHA256}:${sha256(raw)}`,
    );

    const auth = await fetch(url, {
        headers: {
            Authorization: `Bearer ${env.ACTIONS_ID_TOKEN_REQUEST_TOKEN}`,
        },
        redirect: "manual",
        signal: AbortSignal.timeout(30_000),
    });

    if (!auth.ok) {
        return auth;
    }

    const {value} = await auth.json();

    if (typeof value !== "string" || !value) {
        throw new Error("Missing OIDC token");
    }

    return fetch(endpoint, {
        method: "PUT",
        headers: {
            Authorization: `Bearer ${value}`,
            "Content-Type": "application/octet-stream",
            "Content-Length": String(bytes),
            "X-Artifact-Metadata": raw.toString("base64url"),
        },
        body: createReadStream(path),
        duplex: "half",
        redirect: "manual",
        signal: AbortSignal.timeout(15 * 60_000),
    });
}

export async function upload(env, files) {
    const endpoint = uploadEndpoint(env);

    if (
        !env.ACTIONS_ID_TOKEN_REQUEST_TOKEN
        || !env.ACTIONS_ID_TOKEN_REQUEST_URL?.startsWith("https://")
    ) {
        throw new Error("GitHub OIDC is unavailable");
    }

    for (const {path, ...metadata} of files) {
        if (metadata.sparkle) {
            const {signPackage} = await import("./apiv3-package.mjs");

            metadata.sparkleSignature = await signPackage(
                "sparkle",
                path,
                metadata.sparkleVersion,
            );
        }

        const hash = createHash("sha256");
        let bytes = 0;

        for await (const chunk of createReadStream(path)) {
            hash.update(chunk);
            bytes += chunk.length;
        }

        if (!bytes) {
            throw new Error(`Empty file: ${metadata.name}`);
        }

        const raw = Buffer.from(JSON.stringify({
            ...metadata,
            bytes,
            sha256: hash.digest("hex"),
        }));

        const deadline = Date.now() + 180_000;
        let failures = 0;

        for (; ;) {
            const response = await sendFile(env, endpoint, path, raw, bytes).catch(() => null);

            if (response?.status === 503) {
                const problem = await response.json().catch(() => null);

                if (problem?.code === "RUN_RECOVERY_PENDING" && Date.now() < deadline) {
                    await delay(5000);
                    continue;
                }
            } else {
                await response?.body?.cancel();
            }

            if (response?.ok) {
                break;
            }

            const status = response?.status;

            if (
                ++failures === 3
                || (status && status !== 408 && status !== 429 && status < 500)
            ) {
                throw new Error(
                    `Upload failed: ${metadata.name} (${status ?? "network error"})`,
                );
            }

            await delay(failures * 1000);
        }

        console.log(`Uploaded ${metadata.name} (${bytes} bytes)`);
    }
}

export async function createChecksums(env, plan, path = "release") {
    const rids = plan.matrix.map(job => job.rid).sort();
    const names = releaseArchives(env.CHANNEL, plan);
    const launcher = [];

    for (const rid of rids) {
        const hashes = await readFile(`${path}/${rid}.sha256`, "utf8");

        if (
            !hashes.trim()
            || hashes.trimEnd().split("\n").some(line =>
                !/^[a-f0-9]{64}  [a-z0-9-]+\/[a-zA-Z.]+$/.test(line)
                || !line.startsWith(`  ${rid}/`, 64)
            )
        ) {
            throw new Error("Unexpected launcher hash list");
        }

        launcher.push(hashes.trimEnd());
    }

    const sums = [];

    for (const name of names) {
        const hash = createHash("sha256");

        for await (const chunk of createReadStream(`${path}/${name}`)) {
            hash.update(chunk);
        }

        sums.push(`${hash.digest("hex")}  ${name}`);
    }

    await writeFile(`${path}/SHA256SUMS.launcher`, launcher.join("\n") + "\n");
    await writeFile(`${path}/SHA256SUMS`, sums.join("\n") + "\n");

    const inputs = [...names, "SHA256SUMS", "SHA256SUMS.launcher"];
    const list = inputs.map(name => `${path}/${name}`).join("\n");

    await appendFile(env.GITHUB_OUTPUT, `inputs<<END\n${list}\nEND\n`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const env = process.env;
    const plan = parsePlan(env.CHANNEL, env.BUILD_SPEC);

    switch (process.argv[2]) {
        case "validate":
            uploadEndpoint(env);
            releaseVersion(env);

            await appendFile(
                env.GITHUB_OUTPUT,
                "matrix=" + JSON.stringify({include: plan.matrix}) + "\n",
            );
            break;

        case "checksums":
            await createChecksums(env, plan);
            break;

        case "version":
            await applyVersion(env);
            break;

        case "upload":
            await upload(env, buildFiles(env.CHANNEL, env.RID, plan));
            break;

        case "upload-signatures":
            await upload(env, signatureFiles(env.CHANNEL, plan));
            break;

        default:
            throw new Error("Unknown APIv3 build step");
    }
}