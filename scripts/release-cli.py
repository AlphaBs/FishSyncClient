"""CLI를 Release NativeAOT로 게시하고 독립 실행 배포 ZIP을 만든다."""

import argparse
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile


REPOSITORY = Path(__file__).resolve().parents[1]
SUPPORTED_RIDS = (
    "win-x64", "win-arm64",
    "linux-x64", "linux-arm64",
    "osx-arm64",
)


def host_rid():
    operating_system = {
        "Windows": "win",
        "Linux": "linux",
        "Darwin": "osx",
    }.get(platform.system())
    architecture = {
        "amd64": "x64",
        "x86_64": "x64",
        "arm64": "arm64",
        "aarch64": "arm64",
    }.get(platform.machine().lower())
    if operating_system is None or architecture is None:
        raise ValueError("지원하는 빌드 호스트는 Windows/Linux/macOS x64·ARM64입니다.")
    return f"{operating_system}-{architecture}"


def project_version():
    result = subprocess.run(
        ["dotnet", "msbuild", "cli/cli.csproj", "-getProperty:Version", "-nologo"],
        cwd=REPOSITORY,
        check=True,
        capture_output=True,
        text=True,
    )
    version = result.stdout.strip()
    if not re.fullmatch(r"\d+\.\d+\.\d+(?:[-+][A-Za-z0-9.-]+)?", version):
        raise ValueError(f"cli.csproj의 Version을 확인해 주세요: {version!r}")
    return version


def prepare_package(published, package, rid):
    binary_name = "cli.exe" if rid.startswith("win-") else "cli"
    shutil.copy2(published / binary_name, package / binary_name)
    if not rid.startswith("win-"):
        (package / binary_name).chmod(0o755)
    shutil.copyfile(REPOSITORY / "docs/cli-readme.md", package / "README.md")

    # GUI 설정이나 개인 인증 정보는 배포하지 않고 CLI 기본값만 포함한다.
    defaults = json.loads((REPOSITORY / "config/config.json").read_text(encoding="utf-8-sig"))
    config = {
        "Host": defaults["Host"],
        "BucketId": "",
        "Root": "",
        "WarningPatterns": defaults["WarningPatterns"],
    }
    config_directory = package / "config"
    config_directory.mkdir()
    (config_directory / "config.json").write_text(
        json.dumps(config, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )


def create_archive(package, destination):
    # 새 ZIP을 완성한 뒤 교체하여 실패 시 기존 배포물을 보존한다.
    with tempfile.TemporaryDirectory(prefix=".cli-zip-", dir=destination.parent) as temporary:
        archive_path = Path(temporary) / destination.name
        with zipfile.ZipFile(archive_path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
            for path in sorted(package.rglob("*")):
                if path.is_file():
                    archive.write(path, path.relative_to(package).as_posix())
        os.replace(archive_path, destination)


def sign_macos(binary):
    identity = os.environ.get("APPLE_SIGNING_IDENTITY")
    if not identity:
        result = subprocess.check_output(
            ["security", "find-identity", "-v", "-p", "codesigning"], text=True,
        )
        identities = re.findall(
            r'^\s*\d+\) ([A-Fa-f0-9]{40}) "Developer ID Application:', result, re.MULTILINE,
        )
        if len(identities) != 1:
            raise ValueError("Set APPLE_SIGNING_IDENTITY to a valid Developer ID Application identity.")
        identity = identities[0]

    subprocess.run(
        [
            "codesign", "--force", "--sign", identity, "--identifier", "dev.ksi.fishsync.cli",
            "--options", "runtime", "--timestamp", str(binary),
        ],
        check=True,
    )
    requirement = "=anchor apple generic and certificate leaf[field.1.2.840.113635.100.6.1.13] exists"
    subprocess.run(
        ["codesign", "--verify", "--strict", "-R", requirement, str(binary)],
        check=True,
    )


def notarize_macos(archive):
    profile = os.environ.get("APPLE_NOTARY_PROFILE") or "snowfrost-notary"
    result = subprocess.check_output(
        ["xcrun", "notarytool", "submit", str(archive), "--keychain-profile", profile,
         "--wait", "--output-format", "json"],
        text=True,
    )
    report = json.loads(result)
    print(result)
    if report.get("status") != "Accepted":
        if submission_id := report.get("id"):
            subprocess.run(["xcrun", "notarytool", "log", submission_id, "--keychain-profile", profile])
        raise ValueError("Apple did not accept the CLI ZIP for notarization.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rid", choices=SUPPORTED_RIDS, help="생략하면 현재 OS·아키텍처")
    parser.add_argument("--no-sign", action="store_true", help="macOS 로컬 검증용 ZIP 생성")
    arguments = parser.parse_args()
    current_rid = host_rid()
    rid = arguments.rid or current_rid
    if rid not in SUPPORTED_RIDS:
        parser.error(f"지원하지 않는 빌드 대상입니다: {rid}")
    macos = rid == "osx-arm64"
    if macos and current_rid != rid:
        parser.error("macOS CLI는 Apple Silicon 네이티브 환경에서 빌드해야 합니다.")
    if arguments.no_sign and not macos:
        parser.error("--no-sign은 macOS 빌드에서만 사용할 수 있습니다.")
    if rid.split("-")[0] != current_rid.split("-")[0]:
        parser.error("NativeAOT는 대상 OS에서 빌드해야 합니다. 해당 OS에서 실행해 주세요.")

    version = project_version()
    suffix = "-unsigned" if arguments.no_sign else ""
    staging = REPOSITORY / "artifacts/staging/cli" / f"{rid}{suffix}"
    releases = REPOSITORY / "artifacts/releases"
    staging.parent.mkdir(parents=True, exist_ok=True)
    releases.mkdir(parents=True, exist_ok=True)
    destination = releases / f"FishSyncClientCli-{rid}-{version}{suffix}.zip"

    # 매번 빈 디렉토리에서 게시해 이전 결과물과 개인 파일이 섞이지 않게 한다.
    with tempfile.TemporaryDirectory(prefix=f".{rid}-", dir=staging.parent) as temporary:
        working_directory = Path(temporary)
        published = working_directory / "publish"
        package = working_directory / "package"
        package.mkdir()
        subprocess.run(
            [
                "dotnet", "publish", "cli/cli.csproj",
                "-c", "Release", "-r", rid,
                "--self-contained", "true",
                "-p:DebugType=None", "-p:DebugSymbols=false",
                "-o", str(published),
            ],
            cwd=REPOSITORY,
            check=True,
        )
        prepare_package(published, package, rid)
        if macos and not arguments.no_sign:
            sign_macos(package / "cli")
            pending_archive = working_directory / destination.name
            create_archive(package, pending_archive)
            notarize_macos(pending_archive)
            os.replace(pending_archive, destination)
        else:
            create_archive(package, destination)
        if staging.exists():
            shutil.rmtree(staging)
        shutil.move(str(package), str(staging))

    print(f"배포 폴더: {staging}")
    print(f"배포 ZIP: {destination}")


if __name__ == "__main__":
    # Windows에서도 리디렉션된 콘솔에 한글 안내를 기록할 수 있도록 한다.
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        raise SystemExit(f"CLI 배포 실패: {error}") from error
