#!/usr/bin/env bash
set -Eeuo pipefail
umask 022
export PATH="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin${PATH:+:${PATH}}"

readonly APP_NAME="HnSqlite"
readonly EXECUTABLE="HnSqlite.Console"
readonly SCRIPT_NAME="install-hnsqlite.sh"
readonly UNIT_FILE="hnsqlite.service"
readonly SERVICE_USER="hnsqlite"
readonly DEFAULT_ROOT_PREFIX="/opt/hnsqlite"

REPO="${HNSQLITE_REPO:-collabskus/hnsqlite2}"
API_URL="${HNSQLITE_API_URL:-https://api.github.com}"
SERVICE_NAME="${HNSQLITE_SERVICE:-hnsqlite}"
PREFIX="${HNSQLITE_PREFIX:-}"
BIN_DIR="${HNSQLITE_BIN_DIR:-}"
TAG=""
KEEP=3
QUIET=0
RESTART=1
INSTALL_SERVICE=0
CHECK_ONLY=0
FORCE=0
TOKEN="${GITHUB_TOKEN:-${GH_TOKEN:-}}"
TMP_DIR=""
STAGING_DIR=""

usage() {
    cat <<EOF
Install or update ${APP_NAME} from the latest GitHub release.

Usage: ${SCRIPT_NAME} [options]

Options:
  --prefix DIR        Installation folder. Default: the folder this script is
                      installed in, otherwise ${DEFAULT_ROOT_PREFIX} as root or
                      \$HOME/.local/opt/hnsqlite as a regular user.
  --bin-dir DIR       Folder for the 'hnsqlite' command link. Default:
                      /usr/local/bin as root, \$HOME/.local/bin otherwise.
  --version TAG       Install this release tag (for example v2.0.57) instead of
                      the latest release. Use with --force to downgrade.
  --keep N            Number of installed releases to keep (minimum 2, default 3).
  --install-service   Root only: create the '${SERVICE_USER}' system user, install
                      the systemd unit '${SERVICE_NAME}.service', enable and start it.
  --no-restart        Do not restart a running '${SERVICE_NAME}' service after updating.
  --check             Only report whether an update is available.
  --force             Reinstall even if the release is already installed.
  -q, --quiet         Print only changes and errors (suitable for cron).
  -h, --help          Show this help.

Environment:
  GITHUB_TOKEN, GH_TOKEN  Optional GitHub token used for API requests. GITHUB_TOKEN
                          wins when both are set. Without a token, anonymous
                          requests are used (60 per hour per IP address).
  HNSQLITE_REPO           Repository to install from (default collabskus/hnsqlite2).
  HNSQLITE_PREFIX, HNSQLITE_BIN_DIR, HNSQLITE_SERVICE
                          Defaults for --prefix, --bin-dir and the service name.

Configuration and data are never stored in the installation folder, so updates
never touch them. Run '${EXECUTABLE} --paths' to see where they live.
EOF
}

timestamp() {
    date -u +%Y-%m-%dT%H:%M:%SZ
}

log() {
    if [[ ${QUIET} -eq 0 ]]; then
        printf '%s %s\n' "$(timestamp)" "$*"
    fi
}

notice() {
    printf '%s %s\n' "$(timestamp)" "$*"
}

warn() {
    printf '%s WARNING: %s\n' "$(timestamp)" "$*" >&2
}

die() {
    printf '%s ERROR: %s\n' "$(timestamp)" "$*" >&2
    exit 1
}

cleanup() {
    if [[ -n ${STAGING_DIR} && -d ${STAGING_DIR} ]]; then
        rm -rf -- "${STAGING_DIR}"
    fi
    if [[ -n ${TMP_DIR} && -d ${TMP_DIR} ]]; then
        rm -rf -- "${TMP_DIR}"
    fi
}

on_error() {
    local exit_code=$?
    printf '%s ERROR: command failed with exit code %s at line %s: %s\n' "$(timestamp)" "${exit_code}" "${BASH_LINENO[0]}" "${BASH_COMMAND}" >&2
}

trap cleanup EXIT
trap on_error ERR

parse_arguments() {
    while [[ $# -gt 0 ]]; do
        case "$1" in
            --prefix)
                [[ $# -ge 2 ]] || die "--prefix needs a value"
                PREFIX="$2"
                shift 2
                ;;
            --bin-dir)
                [[ $# -ge 2 ]] || die "--bin-dir needs a value"
                BIN_DIR="$2"
                shift 2
                ;;
            --version)
                [[ $# -ge 2 ]] || die "--version needs a value"
                TAG="$2"
                shift 2
                ;;
            --keep)
                [[ $# -ge 2 ]] || die "--keep needs a value"
                KEEP="$2"
                shift 2
                ;;
            --install-service)
                INSTALL_SERVICE=1
                shift
                ;;
            --no-restart)
                RESTART=0
                shift
                ;;
            --check)
                CHECK_ONLY=1
                shift
                ;;
            --force)
                FORCE=1
                shift
                ;;
            -q | --quiet)
                QUIET=1
                shift
                ;;
            -h | --help)
                usage
                exit 0
                ;;
            *)
                die "unknown option '$1' (see --help)"
                ;;
        esac
    done

    [[ ${KEEP} =~ ^[0-9]+$ ]] || die "--keep must be a number"
    if [[ ${KEEP} -lt 2 ]]; then
        KEEP=2
    fi

    if [[ -n ${TAG} && ! ${TAG} =~ ^v?[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
        die "--version must look like v2.0.57"
    fi

    [[ ${REPO} =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]] || die "HNSQLITE_REPO must look like owner/name"
    [[ ${SERVICE_NAME} =~ ^[A-Za-z0-9_.@-]+$ ]] || die "the service name contains unsupported characters"
}

check_dependencies() {
    local missing=()
    local dependency
    for dependency in curl jq tar gzip sha256sum flock mktemp uname readlink sed awk sort timeout; do
        if ! command -v "${dependency}" > /dev/null 2>&1; then
            missing+=("${dependency}")
        fi
    done

    if [[ ${#missing[@]} -gt 0 ]]; then
        die "missing required commands: ${missing[*]}. On Debian or Ubuntu run: sudo apt-get install --yes ${missing[*]}"
    fi
}

resolve_locations() {
    local script_path script_dir
    script_path="$(readlink -f -- "${BASH_SOURCE[0]}")"
    script_dir="$(dirname -- "${script_path}")"

    if [[ -z ${PREFIX} ]]; then
        if [[ "$(basename -- "$(dirname -- "${script_dir}")")" == "releases" && -f "${script_dir}/${EXECUTABLE}" ]]; then
            PREFIX="$(dirname -- "$(dirname -- "${script_dir}")")"
        elif [[ ${EUID} -eq 0 ]]; then
            PREFIX="${DEFAULT_ROOT_PREFIX}"
        else
            PREFIX="${HOME:?HOME is not set}/.local/opt/hnsqlite"
        fi
    fi

    if [[ -z ${BIN_DIR} ]]; then
        if [[ ${EUID} -eq 0 ]]; then
            BIN_DIR="/usr/local/bin"
        else
            BIN_DIR="${HOME:?HOME is not set}/.local/bin"
        fi
    fi

    [[ ${PREFIX} == /* ]] || die "the installation folder must be an absolute path: ${PREFIX}"
    [[ ${BIN_DIR} == /* ]] || die "the command folder must be an absolute path: ${BIN_DIR}"
    [[ ${PREFIX} =~ ^[A-Za-z0-9/._-]+$ ]] || die "the installation folder may only contain letters, digits and / . _ -: ${PREFIX}"
    PREFIX="${PREFIX%/}"
}

detect_runtime() {
    local machine architecture
    machine="$(uname -m)"

    case "${machine}" in
        x86_64 | amd64) architecture="x64" ;;
        aarch64 | arm64) architecture="arm64" ;;
        armv7l | armv7* | armv8l | armhf) architecture="arm" ;;
        *) die "unsupported CPU architecture '${machine}'" ;;
    esac

    if [[ ${architecture} == "arm64" ]] && [[ "$(getconf LONG_BIT 2> /dev/null || echo 64)" == "32" ]]; then
        architecture="arm"
    fi

    if [[ "$(uname -s)" != "Linux" ]]; then
        die "this installer supports Linux only; download other builds from https://github.com/${REPO}/releases"
    fi

    if compgen -G "/lib/ld-musl-*" > /dev/null || (ldd --version 2>&1 || true) | grep -qi musl; then
        RUNTIME="linux-musl-${architecture}"
    else
        RUNTIME="linux-${architecture}"
    fi

    log "Detected runtime ${RUNTIME}"
}

configure_curl() {
    CURL_BASE=(
        --silent
        --show-error
        --location
        --connect-timeout 20
        --max-time 900
        --retry 5
        --retry-delay 3
        --retry-connrefused
        --user-agent "hnsqlite-installer"
    )

    if [[ ${API_URL} == https://* ]]; then
        CURL_BASE+=(--proto "=https" --proto-redir "=https" --tlsv1.2)
    else
        warn "using a non-HTTPS API address: ${API_URL}"
    fi

    AUTH_ARGS=()
    if [[ -n ${TOKEN} ]]; then
        printf 'Authorization: Bearer %s\n' "${TOKEN}" > "${TMP_DIR}/auth.header"
        chmod 600 "${TMP_DIR}/auth.header"
        AUTH_ARGS=(--header "@${TMP_DIR}/auth.header")
        log "Using a GitHub token for API requests"
    fi
}

drop_token() {
    warn "the GitHub token was rejected; continuing without it"
    TOKEN=""
    AUTH_ARGS=()
    rm -f -- "${TMP_DIR}/auth.header"
}

api_get() {
    local url="$1" output="$2" status
    while true; do
        status="$(curl "${CURL_BASE[@]}" ${AUTH_ARGS[@]+"${AUTH_ARGS[@]}"} \
            --header "Accept: application/vnd.github+json" \
            --header "X-GitHub-Api-Version: 2022-11-28" \
            --output "${output}" \
            --write-out '%{http_code}' \
            "${url}")" || status="000"

        case "${status}" in
            200) return 0 ;;
            401)
                if [[ -n ${TOKEN} ]]; then
                    drop_token
                    continue
                fi
                die "GitHub answered 401 Unauthorized for ${url}"
                ;;
            403 | 429)
                die "GitHub refused the request (HTTP ${status}), probably because of the rate limit. Set GITHUB_TOKEN or GH_TOKEN, or try again later."
                ;;
            404) die "not found: ${url}. Check the repository name and release tag." ;;
            000) die "could not reach ${API_URL}. Check the network connection and DNS." ;;
            *) die "GitHub answered HTTP ${status} for ${url}" ;;
        esac
    done
}

download_asset() {
    local url="$1" output="$2"
    if ! curl "${CURL_BASE[@]}" ${AUTH_ARGS[@]+"${AUTH_ARGS[@]}"} \
        --fail \
        --header "Accept: application/octet-stream" \
        --output "${output}" \
        "${url}"; then
        if [[ -n ${TOKEN} ]]; then
            drop_token
            curl "${CURL_BASE[@]}" --fail --header "Accept: application/octet-stream" --output "${output}" "${url}" ||
                die "could not download ${url}"
        else
            die "could not download ${url}"
        fi
    fi
}

fetch_release() {
    local release_url latest_tag
    if [[ -n ${TAG} ]]; then
        [[ ${TAG} == v* ]] || TAG="v${TAG}"
        release_url="${API_URL}/repos/${REPO}/releases/tags/${TAG}"
        log "Reading release information from ${release_url}"
        api_get "${release_url}" "${TMP_DIR}/release.json"
    else
        release_url="${API_URL}/repos/${REPO}/releases?per_page=20"
        log "Reading release information from ${release_url}"
        api_get "${release_url}" "${TMP_DIR}/releases.json"

        jq -c --arg runtime "${RUNTIME}" '
            first(
                .[]
                | select((.draft | not) and (.prerelease | not))
                | . as $release
                | ($release.tag_name | ltrimstr("v")) as $version
                | select(any($release.assets[]?; .name == ("hnsqlite-" + $version + "-" + $runtime + ".tar.gz")))
            ) // empty' "${TMP_DIR}/releases.json" > "${TMP_DIR}/release.json"

        [[ -s "${TMP_DIR}/release.json" ]] || die "none of the 20 newest releases of ${REPO} has a build for ${RUNTIME} yet"

        latest_tag="$(jq -r 'first(.[] | select((.draft | not) and (.prerelease | not)) | .tag_name) // empty' "${TMP_DIR}/releases.json")"
        if [[ -n ${latest_tag} && ${latest_tag} != "$(jq -r '.tag_name' "${TMP_DIR}/release.json")" ]]; then
            log "The newest release ${latest_tag} has no ${RUNTIME} build yet; using the newest release that has one"
        fi
    fi

    RELEASE_TAG="$(jq -r '.tag_name // empty' "${TMP_DIR}/release.json")"
    [[ ${RELEASE_TAG} =~ ^v?[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "unexpected release tag '${RELEASE_TAG}'"
    VERSION="${RELEASE_TAG#v}"
    ASSET_NAME="hnsqlite-${VERSION}-${RUNTIME}.tar.gz"
}

version_is_newer() {
    local candidate="$1" baseline="$2"
    [[ -n ${baseline} && ${candidate} != "${baseline}" ]] || return 1
    [[ "$(printf '%s\n%s\n' "${candidate}" "${baseline}" | sort -t. -k1,1n -k2,2n -k3,3n | tail -n 1)" == "${candidate}" ]]
}

installed_version() {
    if [[ -f "${PREFIX}/current/VERSION" ]]; then
        tr -d '[:space:]' < "${PREFIX}/current/VERSION"
    fi
}

asset_field() {
    local name="$1" field="$2"
    jq -r --arg name "${name}" --arg field "${field}" \
        'first(.assets[]? | select(.name == $name) | .[$field]) // empty' \
        "${TMP_DIR}/release.json"
}

verify_archive() {
    local archive="$1" actual expected digest checksum_url verified=0
    actual="$(sha256sum -- "${archive}" | awk '{print $1}')"

    digest="$(asset_field "${ASSET_NAME}" digest)"
    if [[ ${digest} == sha256:* ]]; then
        expected="${digest#sha256:}"
        [[ ${expected,,} == "${actual}" ]] || die "SHA-256 mismatch for ${ASSET_NAME}: GitHub reports ${expected}, downloaded file is ${actual}"
        verified=1
        log "SHA-256 matches the digest recorded by GitHub"
    fi

    checksum_url="$(asset_field "${ASSET_NAME}.sha256" url)"
    if [[ -n ${checksum_url} ]]; then
        download_asset "${checksum_url}" "${TMP_DIR}/archive.sha256"
        expected="$(awk 'NR == 1 {print tolower($1)}' "${TMP_DIR}/archive.sha256")"
        [[ ${expected} =~ ^[0-9a-f]{64}$ ]] || die "the published checksum file for ${ASSET_NAME} is malformed"
        [[ ${expected} == "${actual}" ]] || die "SHA-256 mismatch for ${ASSET_NAME}: checksum file says ${expected}, downloaded file is ${actual}"
        verified=1
        log "SHA-256 matches ${ASSET_NAME}.sha256"
    fi

    [[ ${verified} -eq 1 ]] || die "no checksum is published for ${ASSET_NAME}; refusing to install an unverified file"
}

validate_archive_entries() {
    local archive="$1" listing entry type name
    listing="$(tar -tvzf "${archive}")" || die "the downloaded archive is not a valid gzip tarball"

    while IFS= read -r entry; do
        [[ -n ${entry} ]] || continue
        type="${entry:0:1}"
        name="${entry##* }"
        [[ ${type} == "-" || ${type} == "d" ]] || die "the archive contains an unsupported entry: ${name}"
        [[ ${name} == "./" || ${name} =~ ^\./[A-Za-z0-9._-]+$ || ${name} =~ ^[A-Za-z0-9._-]+$ ]] || die "the archive contains an unexpected path: ${name}"
        [[ ${name} != *..* ]] || die "the archive contains an unexpected path: ${name}"
    done <<< "${listing}"
}

atomic_symlink() {
    local target="$1" link="$2" temporary
    temporary="$(dirname -- "${link}")/.$(basename -- "${link}").tmp.$$"
    ln -sfn -- "${target}" "${temporary}"
    if mv --help 2>&1 | grep -q -- '--no-target-directory'; then
        mv -Tf -- "${temporary}" "${link}"
    else
        rm -f -- "${link}"
        mv -f -- "${temporary}" "${link}"
    fi
}

systemctl_command() {
    if [[ ${EUID} -eq 0 ]]; then
        systemctl "$@"
    else
        systemctl --user "$@"
    fi
}

service_is_active() {
    command -v systemctl > /dev/null 2>&1 && systemctl_command is-active --quiet "${SERVICE_NAME}.service" 2> /dev/null
}

install_release() {
    local archive="${TMP_DIR}/${ASSET_NAME}" asset_url target previous_target probe_output
    asset_url="$(asset_field "${ASSET_NAME}" url)"
    [[ -n ${asset_url} ]] || die "release ${RELEASE_TAG} has no build named ${ASSET_NAME}. Builds for ${RUNTIME} may not be published; see https://github.com/${REPO}/releases/tag/${RELEASE_TAG}"

    log "Downloading ${ASSET_NAME}"
    download_asset "${asset_url}" "${archive}"
    verify_archive "${archive}"
    validate_archive_entries "${archive}"

    STAGING_DIR="${PREFIX}/releases/.staging-${VERSION}-$$"
    rm -rf -- "${STAGING_DIR}"
    mkdir -p -- "${STAGING_DIR}"
    tar -xzf "${archive}" -C "${STAGING_DIR}" --no-same-owner --no-same-permissions

    [[ -f "${STAGING_DIR}/${EXECUTABLE}" ]] || die "the archive does not contain ${EXECUTABLE}"
    chmod 0755 -- "${STAGING_DIR}/${EXECUTABLE}"
    if [[ -f "${STAGING_DIR}/${SCRIPT_NAME}" ]]; then
        chmod 0755 -- "${STAGING_DIR}/${SCRIPT_NAME}"
    fi
    chmod -R go-w -- "${STAGING_DIR}"

    if ! probe_output="$(timeout 60 "${STAGING_DIR}/${EXECUTABLE}" --version 2>&1)"; then
        die "the downloaded ${EXECUTABLE} does not run on this machine: ${probe_output}"
    fi
    log "Verified that the new build starts: ${probe_output}"

    printf '%s\n' "${VERSION}" > "${STAGING_DIR}/VERSION"
    chmod 0644 -- "${STAGING_DIR}/VERSION"

    target="${PREFIX}/releases/${VERSION}"
    previous_target=""
    if [[ -e ${target} ]]; then
        previous_target="${PREFIX}/releases/.replaced-${VERSION}-$$"
        mv -- "${target}" "${previous_target}"
    fi
    mv -- "${STAGING_DIR}" "${target}"
    STAGING_DIR=""

    atomic_symlink "releases/${VERSION}" "${PREFIX}/current"

    if [[ -n ${previous_target} ]]; then
        rm -rf -- "${previous_target}"
    fi

    mkdir -p -- "${BIN_DIR}"
    atomic_symlink "${PREFIX}/current/${EXECUTABLE}" "${BIN_DIR}/hnsqlite"
}

prune_releases() {
    local current_target name
    local -a versions=()
    current_target="$(readlink -- "${PREFIX}/current" 2> /dev/null || true)"
    current_target="${current_target##*/}"

    for name in "${PREFIX}"/releases/.staging-* "${PREFIX}"/releases/.replaced-*; do
        if [[ -e ${name} ]]; then
            rm -rf -- "${name}"
        fi
    done

    for name in "${PREFIX}"/releases/*/; do
        name="${name%/}"
        name="${name##*/}"
        if [[ ${name} =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
            versions+=("${name}")
        fi
    done

    if [[ ${#versions[@]} -le ${KEEP} ]]; then
        return 0
    fi

    local -a sorted=()
    mapfile -t sorted < <(printf '%s\n' "${versions[@]}" | sort -t. -k1,1n -k2,2n -k3,3n)

    local remove_count=$((${#sorted[@]} - KEEP)) index
    for ((index = 0; index < remove_count; index++)); do
        name="${sorted[index]}"
        if [[ ${name} != "${current_target}" ]]; then
            log "Removing old release ${name}"
            rm -rf -- "${PREFIX:?}/releases/${name}"
        fi
    done
}

install_service() {
    [[ ${EUID} -eq 0 ]] || die "--install-service must be run as root"
    command -v systemctl > /dev/null 2>&1 || die "--install-service needs systemd"

    local source_unit="${PREFIX}/current/${UNIT_FILE}" destination="/etc/systemd/system/${SERVICE_NAME}.service"
    [[ -f ${source_unit} ]] || die "the installed release does not contain ${UNIT_FILE}"

    if ! id -u "${SERVICE_USER}" > /dev/null 2>&1; then
        log "Creating system user ${SERVICE_USER}"
        useradd --system --user-group --home-dir /var/lib/hnsqlite --no-create-home --shell /usr/sbin/nologin "${SERVICE_USER}"
    fi

    sed "s#${DEFAULT_ROOT_PREFIX}/#${PREFIX}/#g" "${source_unit}" > "${destination}.tmp"
    chmod 0644 -- "${destination}.tmp"
    mv -f -- "${destination}.tmp" "${destination}"

    systemctl daemon-reload
    systemctl enable "${SERVICE_NAME}.service"
    systemctl restart "${SERVICE_NAME}.service"
    notice "Installed, enabled and started ${SERVICE_NAME}.service. Follow it with: journalctl -u ${SERVICE_NAME} -f"
}

restart_service() {
    if [[ ${RESTART} -eq 1 ]] && service_is_active; then
        log "Restarting ${SERVICE_NAME}.service"
        if systemctl_command restart "${SERVICE_NAME}.service"; then
            notice "Restarted ${SERVICE_NAME}.service"
        else
            warn "could not restart ${SERVICE_NAME}.service; it keeps running the previous release until restarted"
        fi
    fi
}

main() {
    parse_arguments "$@"
    check_dependencies
    resolve_locations
    detect_runtime

    TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/hnsqlite-install.XXXXXXXXXX")"
    configure_curl
    fetch_release

    local current
    current="$(installed_version)"

    if [[ ${CHECK_ONLY} -eq 1 ]]; then
        if [[ ${current} == "${VERSION}" ]] || version_is_newer "${current}" "${VERSION}"; then
            notice "${APP_NAME} ${current} is installed and up to date"
        elif [[ -z ${current} ]]; then
            notice "${APP_NAME} is not installed in ${PREFIX}; ${VERSION} is available"
        else
            notice "Update available: ${current} -> ${VERSION}"
        fi
        return 0
    fi

    if ! mkdir -p -- "${PREFIX}/releases" 2> /dev/null || [[ ! -w ${PREFIX} ]]; then
        die "cannot write to ${PREFIX}. Run as root (sudo) or choose another folder with --prefix."
    fi

    exec 9> "${PREFIX}/.install.lock"
    if ! flock --nonblock 9; then
        log "Another installation is running in ${PREFIX}; nothing to do"
        return 0
    fi

    current="$(installed_version)"

    if [[ ${current} == "${VERSION}" && ${FORCE} -eq 0 ]]; then
        log "${APP_NAME} ${VERSION} is already installed in ${PREFIX}"
    elif [[ -z ${TAG} && ${FORCE} -eq 0 ]] && version_is_newer "${current}" "${VERSION}"; then
        log "${APP_NAME} ${current} is newer than the newest available release ${VERSION}; nothing to do"
    else
        install_release
        if [[ -z ${current} ]]; then
            notice "Installed ${APP_NAME} ${VERSION} in ${PREFIX}"
            notice "Run it with: ${BIN_DIR}/hnsqlite (use --paths to see where data is stored)"
            notice "Keep it updated with: ${PREFIX}/current/${SCRIPT_NAME} --quiet"
        else
            notice "Updated ${APP_NAME} from ${current} to ${VERSION}"
        fi
        if [[ ${INSTALL_SERVICE} -eq 0 ]]; then
            restart_service
        fi
    fi

    if [[ ${INSTALL_SERVICE} -eq 1 ]]; then
        install_service
    fi

    prune_releases
}

main "$@"
