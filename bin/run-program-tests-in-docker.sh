#!/usr/bin/env sh
set -e

# Synopsis:
# Test bin/build-program.sh and bin/run-program.sh in the test runner Docker image,
# on each program in program-tests/.
# The test runner Docker image is built automatically.

# Output:
# Outputs the diff of the expected calls against the calls that each program made.

# Example:
# ./bin/run-program-tests-in-docker.sh

# Build the Docker image
docker build --rm -t exercism/vbnet-test-runner .

# Run the tests in a container with no network. The programs and the test script are copied in.
container=$(docker create --network none --workdir /opt/test-runner \
    --entrypoint /opt/test-runner/bin/run-program-tests.sh exercism/vbnet-test-runner)
docker cp "${PWD}/program-tests" "${container}:/opt/test-runner/program-tests"
docker cp "${PWD}/bin/run-program-tests.sh" "${container}:/opt/test-runner/bin/run-program-tests.sh"
exit_code=0
docker start --attach "${container}" || exit_code=$?
docker rm "${container}" >/dev/null
exit "${exit_code}"
