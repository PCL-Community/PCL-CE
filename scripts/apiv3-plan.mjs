const platforms = {
    windows: {
        rid: "win",
        runner: "windows-latest",
        direct: "portable",
    },
    macos: {
        rid: "osx",
        runner: "macos-latest",
        direct: "macos-app",
    },
    linux: {
        rid: "linux",
        runner: "ubuntu-latest",
        direct: "tar-gz",
    },
};

export function parsePlan(channel, json) {
    const spec = JSON.parse(json);

    if (
        !Number.isSafeInteger(spec.attempt)
        || spec.attempt < 1
        || !Array.isArray(spec.targets)
        || !spec.targets.length
        || spec.targets.length > 6
        || typeof spec.github !== "boolean"
        || typeof spec.sparkle !== "boolean"
        || !Array.isArray(spec.repositories)
        || new Set(spec.repositories).size !== spec.repositories.length
        || !spec.repositories.every((r) => ["apt", "rpm"].includes(r))
        || !["stable", "beta", "nightly"].includes(channel)
        || (channel === "nightly" && spec.github)
    ) {
        throw new Error("Invalid release destinations or build attempt");
    }

    const seen = new Set();

    const matrix = spec.targets.map(({platform, arch, packageFormat}) => {
        if (
            !Object.hasOwn(platforms, platform)
            || !["arm64", "x64"].includes(arch)
            || platforms[platform].direct !== packageFormat
        ) {
            throw new Error("Unsupported direct update target");
        }

        const entry = platforms[platform];
        const rid = `${entry.rid}-${arch}`;

        if (seen.has(rid)) {
            throw new Error("Duplicate build target");
        }

        seen.add(rid);

        const cpu = arch === "arm64" ? "ARM64" : "x64";

        return {
            rid,
            platform: cpu,
            target: `${platform}_${cpu}`,
            runner: rid === "linux-arm64" ? "ubuntu-24.04-arm" : entry.runner,
        };
    });

    if (spec.repositories.length && !spec.targets.some((t) => t.platform === "linux")) {
        throw new Error("Linux software repositories require a Linux target");
    }

    if (
        spec.sparkle
        && (!spec.targets.some((t) => t.platform === "macos")
            || !Number.isSafeInteger(spec.macBuildNumber)
            || spec.macBuildNumber < 1)
    ) {
        throw new Error("Sparkle requires a macOS target and a numeric build version");
    }

    return {
        github: spec.github,
        repositories: spec.repositories,
        matrix,
        sparkleVersion: spec.sparkle ? String(spec.macBuildNumber) : undefined,
    };
}

export function buildFiles(channel, rid, plan) {
    const job = plan.matrix.find((entry) => entry.rid === rid);

    if (!job) {
        throw new Error("Unexpected build target");
    }

    const [platform] = job.target.split("_");
    const [, arch] = rid.split("-");
    const config = channel === "stable" ? "Release" : "Beta";
    const prefix = `PCL2_CE_${config}_${job.target}`;
    const files = [];

    function add(suffix, {format, repository, github = false}) {
        const name = prefix + suffix;
        const directExe = format === "single_file";
        const path = directExe ? `dist/${rid}/PCL.Launcher.exe` : `dist/${name}`;
        const file = {
            path,
            name,
            publish: plan.github && github,
        };

        if (format) {
            file.target = {
                platform,
                arch,
                packageFormat: platforms[platform].direct,
                format,
            };

            if (platform === "macos" && plan.sparkleVersion) {
                Object.assign(file, {
                    arch,
                    sparkle: true,
                    sparkleVersion: plan.sparkleVersion,
                });
            }
        }

        if (repository && plan.repositories.includes(repository)) {
            file.repository = repository;
            file.arch = arch;
        }

        if (platform === "macos" && suffix === ".dmg" && plan.sparkleVersion) {
            file.publish = true;
            file.installerFor = `${prefix}.zip`;
        }

        if (file.publish || file.target || file.repository) {
            files.push(file);
        }
    }

    switch (platform) {
        case "windows":
            add(".exe", {format: "single_file"});
            add(".zip", {github: true});
            break;

        case "linux":
            add(".tar.gz", {format: "tar_gz", github: true});
            add(arch === "arm64" ? "_arm64.deb" : "_amd64.deb", {
                repository: "apt",
                github: true,
            });
            add(arch === "arm64" ? "_aarch64.rpm" : "_x86_64.rpm", {
                repository: "rpm",
                github: true,
            });
            break;

        case "macos":
            add(".zip", {format: "zip"});
            add(".dmg", {github: true});
            break;
    }

    return files;
}

export function releaseArchives(channel, plan) {
    if (!plan.github || channel === "nightly") {
        throw new Error("The plan does not publish a GitHub release");
    }

    return plan.matrix
        .flatMap(({rid}) => buildFiles(channel, rid, plan))
        .filter((file) => file.publish)
        .map((file) => file.name)
        .sort();
}

export function signatureFiles(channel, plan) {
    const checksums = ["SHA256SUMS", "SHA256SUMS.launcher"];
    const inputs = [...releaseArchives(channel, plan), ...checksums];

    return [...checksums, ...inputs.map((name) => `${name}.sigstore.json`)].map((name) => ({
        name,
        path: `release/${name}`,
        publish: true,
    }));
}
