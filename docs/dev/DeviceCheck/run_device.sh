#!/bin/bash
# Installs the NEON check APK on one phone, runs it, waits for its summary, saves the log and uninstalls it.
# Usage: run_device.sh <serial> <apk> <log out>
# WAIT_FOR="NEONBENCH done" waits for the benchmark too (an APK with Resources/bench.bytes)
ADB="/c/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb.exe"
SERIAL="$1"; APK="$2"; OUT="$3"; PKG=com.saesentsessis.uvjsonneoncheck
A() { "$ADB" -s "$SERIAL" "$@"; }
echo "$(date +%T) $SERIAL: install"
# SKIP_INSTALL=1: the APK is already on the phone (each install may ask on the phone)
if [ "${SKIP_INSTALL:-0}" = 1 ]; then RESULT=Success; else RESULT=$(A install -r "$APK" 2>&1 | grep -E "Success|Failure|failed" | tail -1); fi
echo "$RESULT"
if [ "$RESULT" != "Success" ]; then echo "$(date +%T) $SERIAL: install failed, stopping"; exit 1; fi
ACTIVITY=$(A shell cmd package resolve-activity --brief -c android.intent.category.LAUNCHER $PKG | tail -1 | tr -d '\r')
echo "$(date +%T) $SERIAL: activity $ACTIVITY"
A shell am force-stop $PKG
A logcat -c
A shell am start -n "$ACTIVITY" >/dev/null
for i in $(seq 1 240); do
	sleep 2
	if A logcat -d -s Unity | grep -q "${WAIT_FOR:-NEONCHECK done}\|NEONCHECK exception"; then break; fi
	# A Burst abort ends the run without either line (InvalidOperationException), and a crash ends the app
	if A logcat -d -s Unity | grep -q "Exception"; then echo "EXCEPTION, see $OUT"; break; fi
	# (asked twice, by a shell that answers: adb itself may be restarting)
	STATE=$(A shell "pidof $PKG || echo gone" 2>/dev/null | tr -d '\r')
	if [ "$i" -gt 2 ] && [ "$STATE" = gone ] && [ "$LAST" = gone ]; then echo "THE APP IS NOT RUNNING, see $OUT"; break; fi
	LAST="$STATE"
done
A logcat -d -s Unity > "$OUT"
grep -E "NEONCHECK|NEONBENCH (core|cpu|done)" "$OUT" | sed -E 's/^.*(NEONCHECK|NEONBENCH)/\1/' | head -60
A shell am force-stop $PKG
# KEEP=1: leave it installed, so that the next run is an update and the phone doesn't ask again
[ "${KEEP:-0}" = 1 ] || A uninstall $PKG | tail -1
echo "$(date +%T) $SERIAL: finished"
