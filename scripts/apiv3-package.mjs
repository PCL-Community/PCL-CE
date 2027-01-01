import {createHash} from "node:crypto";
import {createReadStream, createWriteStream} from "node:fs";
import {rename, rm} from "node:fs/promises";
import {pipeline} from "node:stream/promises";
import {parseArgs} from "node:util";
import {setTimeout as delay} from "node:timers/promises";

export async function signPackage(kind, path, sparkleVersion = null) {
    const env = process.env;
    const endpoint = new URL(env.APIV3_PACKAGE_SIGNER_URL);
    const issuer = new URL(env.ACTIONS_ID_TOKEN_REQUEST_URL);

    if (
        endpoint.protocol !== "https:"
        || endpoint.username
        || endpoint.password
        || endpoint.search
        || endpoint.hash
        || issuer.protocol !== "https:"
        || !env.ACTIONS_ID_TOKEN_REQUEST_TOKEN
        || env.EXPECTED_SHA !== env.GITHUB_SHA
        || !/^[a-f0-9]{64}$/.test(env.PLAN_SHA256)
        || !env.PLAN_ID
    ) {
        throw new Error("Invalid package signer settings");
    }

    const hash = createHash("sha256");
    let bytes = 0;

    for await (const chunk of createReadStream(path)) {
        hash.update(chunk);
        bytes += chunk.length;
    }

    const raw = Buffer.from(JSON.stringify({
        kind,
        arch: env.RID.split("-")[1],
        channel: env.CHANNEL,
        version: env.VERSION,
        sparkleVersion,
        plan: env.PLAN_ID,
        approval: env.PLAN_SHA256,
        bytes,
        sha256: hash.digest("hex"),
    }));

    issuer.searchParams.set(
        "audience",
        "apiv3:package:v1:" + createHash("sha256").update(raw).digest("hex"),
    );

    const deadline = Date.now() + 180_000;
    let response;

    for (;;) {
        const auth = await fetch(issuer, {
            headers: {
                Authorization: "Bearer " + env.ACTIONS_ID_TOKEN_REQUEST_TOKEN,
            },
            redirect: "error",
            signal: AbortSignal.timeout(30_000),
        });

        if (!auth.ok) {
            throw new Error("Package OIDC failed");
        }

        const {value} = await auth.json();

        if (typeof value !== "string" || !value) {
            throw new Error("Missing package OIDC");
        }

        response = await fetch(endpoint, {
            method: "POST",
            redirect: "error",
            duplex: "half",
            signal: AbortSignal.timeout(15 * 60_000),
            body: createReadStream(path),
            headers: {
                Authorization: "Bearer " + value,
                "Content-Type": "application/octet-stream",
                "X-Artifact-Metadata": raw.toString("base64url"),
                "Content-Length": String(bytes),
            },
        });

        if (response.ok) {
            break;
        }

        if (
            response.status === 503
            && Date.now() < deadline
            && (await response.json().catch(() => null))?.code === "RUN_RECOVERY_PENDING"
        ) {
            await delay(5000);
            continue;
        }

        throw new Error("Package signing failed: " + response.status);
    }

    const size = Number(response.headers.get("content-length"));

    if (kind === "sparkle") {
        if (size !== 64) {
            throw new Error("Invalid Sparkle signature length");
        }

        const signature = Buffer.from(await response.arrayBuffer());

        if (signature.length !== size) {
            throw new Error("Incomplete Sparkle signature");
        }

        return signature.toString("base64");
    }

    if (
        kind !== "rpm"
        || !Number.isSafeInteger(size)
        || size < bytes
        || size > bytes + 1024 * 1024
    ) {
        throw new Error("Invalid signed RPM length");
    }

    const signed = path + ".signed";

    try {
        await pipeline(response.body, createWriteStream(signed, {flags: "wx"}));
        await rename(signed, path);
    } finally {
        await rm(signed, {force: true});
    }
}

if (process.argv[2] === "--sign-rpm") {
    const {positionals} = parseArgs({
        args: process.argv.slice(3),
        allowPositionals: true,
    });

    if (positionals.length !== 1) {
        throw new Error("Expected a single RPM file");
    }

    await signPackage("rpm", positionals[0]);
}