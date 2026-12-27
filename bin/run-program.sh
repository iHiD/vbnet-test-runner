#!/usr/bin/env sh

# Synopsis:
# Run the program that bin/build-program.sh built in a folder, once.

# Arguments:
# $1: path to the folder that holds the built program

# Environment:
# INTEROP_CALLS and INTEROP_REPLIES are the paths of two named pipes, set by the caller.
# The program inherits them, and its library uses them to talk to the caller.

# Output:
# The program's output, error output and exit code.

# Example:
# INTEROP_CALLS=/tmp/calls INTEROP_REPLIES=/tmp/replies ./bin/run-program.sh path/to/program/folder/

if [ "$#" -lt 1 ]; then
    echo "usage: ./bin/run-program.sh path/to/program/folder/" >&2
    exit 1
fi

# The program inherits this open end of the calls pipe, so a caller that reads
# the pipe until it closes also reads the program's calls.
if [ -n "${INTEROP_CALLS:-}" ]; then
    exec 9> "${INTEROP_CALLS}"
    printf '@launched\ttests.results_per_test\ttests.task_ids\tprograms.stdout\tprograms.stdout_per_line\n' >&9
fi

# The runtime calls this hook before the program starts. It sends each print with its line
# (see docs/programs/stdout_per_line.md).
export DOTNET_STARTUP_HOOKS=/opt/test-runner/stdout-per-line/StdoutPerLine.dll

cd "$1" || exit 1

if [ ! -f .build/program.dll ]; then
    echo "No built program found in $1. Run bin/build-program.sh first." >&2
    exit 1
fi

exec dotnet .build/program.dll
