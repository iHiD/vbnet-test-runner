#!/usr/bin/env sh

# Synopsis:
# Test bin/build-program.sh and bin/run-program.sh on each program in program-tests/.
# Each program is copied to /tmp and built once. A program with an expected_calls.txt file
# is then run, with a stand-in for the caller on the other end of the two named pipes.
# The stand-in answers every call with "ok". A program without that file must fail to build.
# A program with an expected_build_events.txt file must fail to build and send those events.
# A program with an expected_exit_code.txt file must exit with that code.

# Output:
# Outputs the diff of the expected calls against the calls that the stand-in received.

# Example:
# ./bin/run-program-tests.sh

exit_code=0

for test_dir in program-tests/*; do
    test_dir_name=$(basename "${test_dir}")
    work_dir=$(mktemp -d)
    cp -R "${test_dir}" "${work_dir}/program"

    mkfifo "${work_dir}/build-calls"
    cat "${work_dir}/build-calls" >"${work_dir}/build-events.txt" &
    reader=$!
    # The build opens the pipe more than once, so this end stays open until it has finished, as the caller's does
    exec 5>"${work_dir}/build-calls"
    INTEROP_CALLS="${work_dir}/build-calls" bin/build-program.sh "${work_dir}/program" 2>"${work_dir}/build.txt"
    build_exit_code=$?
    exec 5>&-
    wait "${reader}"

    if [ -f "${test_dir}/expected_build_events.txt" ]; then
        echo "${test_dir_name}: comparing the build's events to expected_build_events.txt"
        if [ "${build_exit_code}" -eq 0 ]; then
            echo "${test_dir_name}: the build passed"
            exit_code=1
        fi
        if ! diff "${work_dir}/build-events.txt" "${test_dir}/expected_build_events.txt"; then
            exit_code=1
        fi
        continue
    fi

    if [ ! -f "${test_dir}/expected_calls.txt" ]; then
        echo "${test_dir_name}: checking that the build fails with the error on its line"
        if [ "${build_exit_code}" -eq 0 ] || ! grep -q '^Program.vb(3,9): error' "${work_dir}/build.txt"; then
            echo "${test_dir_name}: the build exited with ${build_exit_code} and printed:"
            cat "${work_dir}/build.txt"
            exit_code=1
        fi
        continue
    fi

    if [ "${build_exit_code}" -ne 0 ]; then
        echo "${test_dir_name}: the build exited with ${build_exit_code} and printed:"
        cat "${work_dir}/build.txt"
        exit_code=1
        continue
    fi

    mkfifo "${work_dir}/calls" "${work_dir}/replies"

    # Opening both pipes for reading and writing means that neither open waits for the program
    exec 3<>"${work_dir}/calls" 4<>"${work_dir}/replies"
    (
        while IFS= read -r call <&3; do
            [ "${call}" = "end" ] && break
            printf "%s\n" "${call}" >>"${work_dir}/calls.txt"
            case "${call}" in @*) continue ;; esac
            echo "ok" >&4
        done
    ) &
    caller=$!

    INTEROP_CALLS="${work_dir}/calls" INTEROP_REPLIES="${work_dir}/replies" \
        bin/run-program.sh "${work_dir}/program" >"${work_dir}/stdout.txt"
    program_exit_code=$?
    echo "end" >&3
    wait "${caller}"
    exec 3>&- 4>&-

    echo "${test_dir_name}: comparing the calls to expected_calls.txt"
    if ! diff "${work_dir}/calls.txt" "${test_dir}/expected_calls.txt"; then
        exit_code=1
    fi
    expected_exit_code=0
    if [ -f "${test_dir}/expected_exit_code.txt" ]; then
        expected_exit_code=$(cat "${test_dir}/expected_exit_code.txt")
    fi
    if [ "${program_exit_code}" -ne "${expected_exit_code}" ]; then
        echo "${test_dir_name}: the program exited with ${program_exit_code}"
        exit_code=1
    fi
done

exit ${exit_code}
