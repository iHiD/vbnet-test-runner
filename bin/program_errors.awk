# Synopsis:
# Turn the errors in a .NET build's output or a program's error output into
# error_raised and error_frame_added events, one per line on the output.

# Usage:
# awk -v mode=compile -v entry=Program.vb -f bin/program_errors.awk build-output
#   One event for each error in MSBuild's canonical form, such as
#   Program.vb(3,9): error BC30451: 'Jump' is not declared. It may be inaccessible due to its protection level. [/x/x.vbproj]
# awk -v mode=runtime -v entry=Program.vb -f bin/program_errors.awk error-output
#   The exception that nothing caught, then the places in the entry file that were running.

function escape(field) {
    gsub(/\\/, "\\\\", field)
    gsub(/\t/, "\\t", field)
    gsub(/\r/, "\\r", field)
    gsub(/\n/, "\\n", field)
    return field
}

function basename(path) {
    sub(/.*\//, "", path)
    return path
}

# The name of the method in a stack frame, without its arguments, its class
# when that is the program's own, or the compiler's decoration of a local function.
function function_name(frame,    name) {
    name = frame
    sub(/\(.*/, "", name)
    if (match(name, /g__[^|]+\|/)) {
        name = substr(name, RSTART + 3, RLENGTH - 4)
    }
    sub(/^Program\./, "", name)
    sub(/^<Main>\$$/, "Main", name)
    return name
}

mode == "compile" && match($0, /^[^ ].*\([0-9]+,[0-9]+(,[0-9]+,[0-9]+)?\): (error|fatal error) [A-Z]+[0-9]+: /) {
    header = substr($0, 1, RLENGTH)
    message = substr($0, RLENGTH + 1)
    sub(/ \[[^]]*\]$/, "", message)
    raw = $0
    sub(/ \[[^]]*\]$/, "", raw)

    file = header
    sub(/\(.*/, "", file)
    position = header
    sub(/^[^(]*\(/, "", position)
    sub(/\).*/, "", position)
    split(position, numbers, ",")
    code = header
    sub(/.*error /, "", code)
    sub(/: $/, "", code)

    key = file "|" position "|" code "|" message
    if (key in seen) next
    seen[key] = 1
    found = 1

    event = "@error_raised\tcompile\t" numbers[1] "\t" escape(code) "\t" escape(message) "\tfile\t" escape(basename(file)) "\tstart_column\t" numbers[2]
    if (numbers[3] != "") event = event "\tend_line\t" numbers[3] "\tend_column\t" (numbers[4] > 1 ? numbers[4] - 1 : numbers[4])
    print event "\traw\t" escape(raw)
    next
}

mode == "compile" {
    output = output (output == "" ? "" : "\n") $0
    next
}

mode == "runtime" && /^Unhandled exception\. / {
    exception = substr($0, length("Unhandled exception. ") + 1)
    raw = $0
    in_exception = 1
    in_frames = 0
    frames = 0
    next
}

mode == "runtime" && in_exception && /^   at / {
    in_frames = 1
    raw = raw "\n" $0
    if (match($0, / in .*:line [0-9]+$/)) {
        place = substr($0, RSTART + 4)
        line = place
        sub(/.*:line /, "", line)
        sub(/:line [0-9]+$/, "", place)
        if (basename(place) == entry) {
            frame = $0
            sub(/^   at /, "", frame)
            sub(/ in .*/, "", frame)
            frames++
            frame_lines[frames] = line
            frame_names[frames] = function_name(frame)
        }
    }
    next
}

mode == "runtime" && in_exception && !in_frames {
    exception = exception "\n" $0
    raw = raw "\n" $0
    next
}

mode == "runtime" && in_exception && in_frames && !/^   at / && !/^   --- End of / {
    in_exception = 0
}

END {
    if (mode == "compile" && !found && output != "") {
        print "@error_raised\tcompile\t\t\t" escape(output)
    }
    if (mode == "runtime" && exception != "") {
        # The first line names the type, then a colon and the message.
        # An inner exception follows on a line that starts with " ---> ".
        type = exception
        sub(/:.*/, "", type)
        sub(/\n.*/, "", type)
        message = substr(exception, length(type) + 1)
        sub(/^: /, "", message)
        line = frames > 0 ? frame_lines[1] : ""
        event = "@error_raised\truntime\t" line "\t" escape(type) "\t" escape(message)
        if (frames > 0) event = event "\tfile\t" entry
        print event "\traw\t" escape(raw)
        for (i = 1; i <= frames; i++) {
            print "@error_frame_added\t" frame_lines[i] "\t" entry "\t" escape(frame_names[i])
        }
    }
}
