#!/usr/bin/env sh

# Synopsis:
# Build the program in a folder once, so bin/run-program.sh can run it any number of times.

# Arguments:
# $1: path to the folder that holds the program and its project file

# Output:
# Nothing if the program builds. The built program is left in the folder's .build folder.
# It is rewritten so that it reports each line of Program.vb as it runs (see docs/programs/executed_lines.md).
# If the program doesn't build, the compiler's errors go to the error output and the exit code is the build's.
# The script also sends an error_raised event to the caller for each error.

# Example:
# ./bin/build-program.sh path/to/program/folder/

if [ "$#" -lt 1 ]; then
    echo "usage: ./bin/build-program.sh path/to/program/folder/" >&2
    exit 1
fi

if [ -n "${INTEROP_CALLS:-}" ]; then
    printf '@launched\ttests.results_per_test\ttests.task_ids\tprograms.stdout\tprograms.executed_lines\tprograms.structured_errors\tprograms.stdout_per_line\n' > "${INTEROP_CALLS}"
fi

line_trace_dir="$(cd "$(dirname "$0")/.." && pwd)/line-trace"

runner_dir=$(cd "$(dirname "$0")/.." && pwd)

cd "$1" || exit 1

project=$(find . -maxdepth 1 -name '*.vbproj' | head -n 1)
if [ -z "${project}" ]; then
    echo "No project file found in $1" >&2
    exit 1
fi

# By default a build leaves an MSBuild process and a compiler server running for the next build.
# These settings turn both off, so that no process outlives this script.
export MSBUILDDISABLENODEREUSE=1
export DOTNET_CLI_USE_MSBUILD_SERVER=0

# The extra targets file makes the build rewrite the compiled program, so that it reports each line of Program.vb
source_file="$(pwd -P)/Program.vb"
build_output=$(dotnet build "${project}" --nologo --verbosity quiet --output .build \
    -p:AssemblyName=program -p:UseSharedCompilation=false \
    -p:CustomAfterMicrosoftCommonTargets="${line_trace_dir}/LineTrace.targets" \
    -p:LineTraceFile="${source_file}" -p:LineTraceFileName="${source_file}" 2>&1)
build_exit_code=$?

if [ "${build_exit_code}" -ne 0 ]; then
    build_output=$(echo "${build_output}" | sed "s|$(pwd -P)/||g")
    echo "${build_output}" >&2
    if [ -n "${INTEROP_CALLS:-}" ]; then
        echo "${build_output}" | awk -v mode=compile -v entry=Program.vb -f "${runner_dir}/bin/program_errors.awk" > "${INTEROP_CALLS}"
    fi
fi

exit "${build_exit_code}"
