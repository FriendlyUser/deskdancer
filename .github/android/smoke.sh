#!/usr/bin/env bash
# Smoke test for the Android build, run on an emulator by .github/workflows/android.yml.
#
#   bash .github/android/smoke.sh DeskDancer.apk out-dir
#
# Installs the APK, grants "display over other apps" the way a person would in Settings,
# puts Mochi on the home screen, makes it dance and drags it, and has Domo do two of his
# actions, Fart and Apple Tree (which takes him across the screen), taking screenshots
# along the way. Then it puts a character in a folder on the phone, chooses that folder in the
# phone's folder picker by tapping through it, shows the character, opens the folder in the
# Files app and switches a move off in the settings. Before the mate is put away it has a
# reminder come up twice: the mate holds up a note, answered with its Done button, and then
# one is answered with the Done button of its notification. check.py then looks at the
# screenshots and the log and decides whether it passed.
#
# A newly started emulator is slow, and Android may put up a box saying that its own home
# screen "isn't responding", which takes every touch. The test waits for the phone to calm
# down before it starts, starts the home screen afresh if it is stuck by then, and answers
# such a box with "Wait" wherever one is up later (see patience).
set -uo pipefail

apk=$1
out=$2
pkg=io.github.friendlyuser.deskdancer
mkdir -p "$out"

shot() { adb exec-out screencap -p > "$out/$1.png"; }
log() { echo "== $*"; }

# Waits until the mate, having started the action $1, is standing about again, for up to
# $2 seconds. The app logs what the mate is doing every two seconds. An emulator that draws
# slowly plays an action slowly, since the app never lets one frame count for more than a
# tenth of a second, so the clock alone does not say when an action is over.
wait_until_done() {
  local action=$1 limit=$2 waited=0
  while [ "$waited" -lt "$limit" ]; do
    if adb logcat -d -s DeskDancer:I \
        | awk -v started="action '$action' started" 'index($0, started) { seen = 1 } seen && /state=Idle clip=idle/ { done = 1 } END { exit !done }'; then
      echo "'$action' is over and the mate is standing about, about ${waited}s after it was looked for"
      return 0
    fi
    sleep 2
    waited=$((waited + 2))
  done
  echo "the mate was not seen standing about within ${limit}s of '$action'"
  return 1
}

# Taps the first thing on the screen whose text, in any case, is $1, as uiautomator sees the
# screen; what it saw is kept as ui-$2.xml.
tap_text() {
  local want=$1 tag=$2 xy
  # What an earlier look left behind is not what is on the screen now.
  adb shell rm -f /sdcard/ui.xml > /dev/null 2>&1
  adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1
  adb pull /sdcard/ui.xml "$out/ui-$tag.xml" > /dev/null 2>&1
  xy=$(python3 - "$out/ui-$tag.xml" "$want" <<'PY'
import re, sys, xml.etree.ElementTree as ET
want = sys.argv[2].lower()
try:
    nodes = list(ET.parse(sys.argv[1]).iter("node"))
except Exception:
    nodes = []
for node in nodes:
    if want in (node.get("text", "").strip().lower(), node.get("content-desc", "").strip().lower()):
        x0, y0, x1, y1 = map(int, re.findall(r"-?\d+", node.get("bounds", "")))
        print((x0 + x1) // 2, (y0 + y1) // 2)
        break
PY
)
  if [ -z "$xy" ]; then
    echo "nothing on the screen says '$want'"
    return 1
  fi
  echo "tapping '$want' at $xy"
  adb shell input tap $xy
}

# An emulated phone with no graphics card is slow, and Android sometimes offers to close an
# app that is taking its time: most often its own home screen, in the minutes after the phone
# was first switched on. That box takes every touch on the screen, so a swipe meant for the
# mate, or a tap meant for the folder picker, never arrives. Android's list of windows says
# when one is up.
box_up() {
  local windows
  windows=$(adb shell dumpsys window windows 2> /dev/null)
  [[ $windows == *"Application Not Responding"* ]]
}
# Which app that is, from the name of the box's window.
hung_app() {
  adb shell dumpsys window windows 2> /dev/null | tr -d '\r' \
    | sed -n 's/.*Application Not Responding: \([A-Za-z0-9._]*\).*/\1/p' | head -1
}
# What Android has to say about an app it found not responding: the reason in its log, and
# from its newest trace file what the app's main thread was doing. $1 names the copy kept.
hung_report() {
  local newest
  echo "-- what Android's log says about it"
  adb logcat -d -b system -b main 2> /dev/null | grep -E "ANR in |ActivityManager: (Reason|Load): " \
    | sed -E 's/^.*ActivityManager: //' | cut -c1-300 | tail -6
  newest=$(adb shell su 0 ls -t /data/anr 2> /dev/null | tr -d '\r' | head -1)
  if [ -n "$newest" ]; then
    adb shell su 0 cat "/data/anr/$newest" > "$out/anr-$1.txt" 2> /dev/null
    echo "-- its main thread, from $newest"
    grep -m 3 -E "^(Subject|Cmd line):" "$out/anr-$1.txt" | cut -c1-300
    awk '/^"main" /{on=1} on{print} on&&/^$/{exit}' "$out/anr-$1.txt" | cut -c1-200 | head -45
  fi
}
# Answers such a box with "Wait", so that it is not in the way of the next touch. There can be
# more than one, one behind the other, and one can take a moment to go, so this looks again
# until none is left: four times at most. Says whether there was a box to answer. $1 names the
# step, for the copies of what was on the screen.
patience() {
  local round answered=1
  for round in 1 2 3 4; do
    box_up || break
    answered=0
    echo "(Android says $(hung_app) isn't responding: choosing Wait)"
    tap_text "Wait" "wait-$1-$round" || true
    sleep 3
  done
  return $answered
}
# How busy the phone is, and how much memory it has left, on one line.
phone_state() {
  echo "load $(adb shell cat /proc/loadavg 2> /dev/null | tr -d '\r' | cut -d' ' -f1-3);" \
    "$(adb shell cat /proc/meminfo 2> /dev/null | tr -d '\r' | grep -E '^(MemTotal|MemAvailable):' | tr -s ' ' | paste -sd' ' -)"
}

log "installing"
adb install -r "$apk" || exit 1
adb shell appops set $pkg SYSTEM_ALERT_WINDOW allow
adb shell pm grant $pkg android.permission.POST_NOTIFICATIONS || true
adb shell wm size
adb shell wm density

# A phone that has only just been switched on for the first time in its life is busy with
# itself, and that is when its home screen is slowest to answer and Android's "isn't
# responding" boxes come thickest. Give it up to two minutes to get through what it has
# queued, then wait until it has calmed down (the load of the last minute under $calm), four
# minutes at most.
calm=6
wait_for_calm() {
  local load
  for _ in $(seq 1 "$1"); do
    load=$(adb shell cat /proc/loadavg 2> /dev/null | tr -d '\r' | cut -d' ' -f1 | cut -d. -f1)
    if [ -n "$load" ] && [ "$load" -lt "$calm" ]; then
      return 0
    fi
    sleep 10
  done
  return 1
}
log "letting the phone settle"
phone_state
timeout 120 adb shell am wait-for-broadcast-idle 2> /dev/null | tail -1
phone_state
wait_for_calm 24
phone_state
# On some runs the phone's home screen comes out of that first rush stuck for good: the box
# comes back after every "Wait", for as long as the test runs, and is in every picture. A
# person would close the home screen and let Android start it again, so that is done here,
# before the test has started: three times at most. (After this, a box is answered with
# "Wait", so that nothing behind the mate changes while it is being looked at.)
for round in 1 2 3; do
  stuck=$(hung_app)
  [ -n "$stuck" ] || break
  echo "(Android says $stuck isn't responding before the test has started: starting it afresh)"
  hung_report "settle-$round"
  adb shell am force-stop "$stuck"
  adb shell input keyevent KEYCODE_HOME
  sleep 20
  wait_for_calm 12
  phone_state
done
patience settle
adb logcat -c

log "home screen, before"
adb shell input keyevent KEYCODE_HOME
# A freshly booted emulator's launcher keeps drawing for a while; wait until it holds still.
for i in $(seq 1 15); do
  sleep 2
  shot 0-home-a
  sleep 1
  shot 0-home
  cmp -s "$out/0-home-a.png" "$out/0-home.png" && { echo "home screen settled"; break; }
done
rm -f "$out/0-home-a.png"
patience home

log "putting the mate on the screen"
adb shell am start -W -n $pkg/.MainActivity --es command start --es character mochi --ez calm true
# First start unpacks the characters and drops the mate in from above.
sleep 12
patience standing
shot 1-standing
# Where Android has put the mate's two windows at this moment, and how it composites them.
adb shell dumpsys window windows > "$out/1-standing-windows.txt"
adb shell dumpsys SurfaceFlinger > "$out/1-standing-surfaceflinger.txt"
log "the mate's layers, as SurfaceFlinger has them"
grep -n -i -A12 "deskdancer" "$out/1-standing-surfaceflinger.txt" | grep -i -E "deskdancer|isOpaque|opaque|alpha|format|z=|zOrder|flags|color|blend" | head -60 || true

log "dancing"
patience dancing
adb shell am start -W -n $pkg/.MainActivity --es command dance
sleep 3
for i in 1 2 3 4 5 6; do
  shot "2-dancing-$i"
  sleep 0.4
done

log "stopping the dance and dragging the mate"
adb shell am start -W -n $pkg/.MainActivity --es command rest
sleep 3
patience drag
adb shell dumpsys window windows > "$out/3-before-drag-windows.txt"

# Swipes up and to the left from the middle of the mate's hit box, as the app last logged it,
# and takes the picture of the mate in the air. Says whether the touch reached the mate.
hit_x=0 hit_y=0 hit_w=0 mid_x=0 mid_y=0
swipe_mate() {
  local hit before after
  hit=$(adb logcat -d -s DeskDancer:I | grep -o 'hit=([0-9-]*,[0-9-]* [0-9]*x[0-9]*)' | tail -1)
  echo "last hit box: $hit"
  if ! [[ $hit =~ hit=\((-?[0-9]+),(-?[0-9]+)\ ([0-9]+)x([0-9]+)\) ]]; then
    echo "no hit box in the log"
    return 2
  fi
  hit_x=${BASH_REMATCH[1]} hit_y=${BASH_REMATCH[2]} hit_w=${BASH_REMATCH[3]}
  mid_x=$(( hit_x + hit_w / 2 ))
  mid_y=$(( hit_y + BASH_REMATCH[4] / 2 ))
  before=$(adb logcat -d -s DeskDancer:I | grep -c "touch down")
  echo "swiping from ($mid_x,$mid_y)"
  adb shell input swipe $mid_x $mid_y $(( mid_x - 150 )) $(( mid_y - 500 )) 700
  sleep 0.3
  shot 3-thrown
  after=$(adb logcat -d -s DeskDancer:I | grep -c "touch down")
  [ "$after" -gt "$before" ]
}

swipe_mate
swiped=$?
if [ "$swiped" -eq 1 ]; then
  # The touch never reached the mate: keep what Android knew about where it went.
  echo "no touch reached the mate; input and window state follow"
  adb shell dumpsys input > "$out/3-input.txt"
  adb shell dumpsys window windows > "$out/3-after-drag-windows.txt"
  # Every window input is offered to, top first, with what each does with a touch.
  sed -n '/Windows:/,/^  [A-Z]/p' "$out/3-input.txt" | grep -E "^ +[0-9]+: name=" \
    | sed -E 's/, (globalScale|applicationInfo\.(name|token)|ownerPid|dispatchingTimeout|hasToken)=[^,]*//g' | head -24
  adb logcat -d | grep -i -E "InputDispatcher|untrusted touch|obscur" | tail -20 || true
  if box_up; then
    # One of Android's own boxes took the touch. Answer it and drag again, twice more at most,
    # and only for as long as there is a box to answer: a touch that is lost with nothing of
    # Android's in the way is the app's own doing, and is left to fail.
    for again in 1 2; do
      patience "drag-again-$again" || break
      swipe_mate
      swiped=$?
      [ "$swiped" -eq 1 ] || break
    done
  else
    # Where across the mate a touch does get through: taps along the middle of the hit box.
    for fx in 15 35 50 65 85; do
      tx=$(( hit_x + hit_w * fx / 100 ))
      before=$(adb logcat -d -s DeskDancer:I | grep -c "touch down")
      adb shell input tap $tx $mid_y
      sleep 1
      after=$(adb logcat -d -s DeskDancer:I | grep -c "touch down")
      echo "tap at ($tx,$mid_y): $([ "$after" -gt "$before" ] && echo reached the mate || echo LOST)"
    done
  fi
fi
if [ "$swiped" -ne 2 ]; then
  sleep 4
  shot 4-landed
fi

log "an action: Domo's Fart"
patience actions
adb shell am start -W -n $pkg/.MainActivity --es command start --es character domo --ez calm true
sleep 6
adb shell am start -W -n $pkg/.MainActivity --es command act --es action action_fart
sleep 3
shot 4-acting
# It runs for a little over seven seconds, and then he stands about again.
wait_until_done action_fart 60

log "an action that goes somewhere: Domo's Apple Tree"
adb shell am start -W -n $pkg/.MainActivity --es command act --es action action_apple_tree
# The tree is up after two seconds, and stays until six.
sleep 3.5
shot 4-tree
# Then he runs off one way and back the other, faints and gets up, for twenty-three
# seconds in all, and stands about.
wait_until_done action_apple_tree 120

# ---- Reminders: the mate holds up a note, and the notification can answer it too ----

# Waits up to $2 seconds for the app's log to have $1 in it at least $3 times (once when left out).
wait_for_log() {
  local want=$1 limit=$2 times=${3:-1} waited=0
  while [ "$waited" -lt "$limit" ]; do
    if [ "$(adb logcat -d -s DeskDancer:I | grep -c -F "$want")" -ge "$times" ]; then
      echo "the app said '$want' after about ${waited}s"
      return 0
    fi
    sleep 1
    waited=$((waited + 1))
  done
  echo "the app did not say '$want' within ${limit}s"
  return 1
}

log "a reminder: the mate holds up a note"
patience reminder
# One that happens once, in blue and with the alarm sound, in eight seconds. (adb shell joins
# its words into one line for the phone's shell, so a title of several words is quoted twice.)
adb shell am start -W -n $pkg/.MainActivity --es command remind --es title "'Drink some water'" \
  --ei seconds 8 --es colour blue --es sound alarm
if wait_for_log "reminder note at (" 60; then
  sleep 2
  shot 5-reminder-note
  adb shell dumpsys window windows > "$out/5-reminder-windows.txt"
  adb shell dumpsys notification --noredact > "$out/5-notifications.txt"
  grep -E "pkg=$pkg|channel=reminder-" "$out/5-notifications.txt" | cut -c1-200 | head -6 || true
  note=$(adb logcat -d -s DeskDancer:I | grep -o 'reminder note at ([0-9-]*,[0-9-]* [0-9]*x[0-9]*) done=([0-9-]*,[0-9-]*)' | tail -1)
  echo "$note"
  if [[ $note =~ done=\(([0-9]+),([0-9]+)\) ]]; then
    for try in 1 2 3; do
      echo "tapping the note's Done at (${BASH_REMATCH[1]},${BASH_REMATCH[2]})"
      adb shell input tap "${BASH_REMATCH[1]}" "${BASH_REMATCH[2]}"
      wait_for_log "reminder answered from the note: done" 8 && break
      patience "note-$try" || break
    done
  fi
  sleep 2
  shot 5-reminder-answered
  adb shell dumpsys notification --noredact > "$out/5-notifications-after.txt"
fi

log "a reminder answered from its notification"
patience notification
adb shell am start -W -n $pkg/.MainActivity --es command remind --es title "Stretch" --ei seconds 5
if wait_for_log "notification put up" 60 2; then
  sleep 2
  adb shell cmd statusbar expand-notifications
  sleep 3
  shot 5-shade
  for try in 1 2 3; do
    tap_text "Done" "shade-done-$try" && wait_for_log "reminder answered from the notification: done" 8 && break
    patience "shade-$try"
    sleep 2
  done
  adb shell cmd statusbar collapse
  sleep 2
fi

log "still running?"
adb shell pidof $pkg && echo "running" || echo "NOT RUNNING"

log "putting the mate away"
patience away
adb shell am start -W -n $pkg/.MainActivity --es command stop
sleep 4
shot 5-home-after

# ---- A character of the user's own, in a folder chosen in the phone's folder picker ----

log "putting a character in a folder on the phone"
# Kori's pictures under a folder name of their own: Kori itself comes in the APK, and a
# character from the folder is what is being tested.
folder=/sdcard/Documents/DeskDancer
adb shell mkdir -p "$folder/my-kori"
adb push characters/kori/character.json characters/kori/*.webp "$folder/my-kori/" > /dev/null
adb shell ls "$folder/my-kori"

log "choosing the folder in the folder picker"
patience picker
adb shell am start -W -n $pkg/.MainActivity --es command choose-folder --es folder Documents/DeskDancer
sleep 5
patience picker-open
shot 6-picker
for step in "Use this folder" "Allow"; do
  for try in 1 2 3; do
    tap_text "$step" "${step// /-}-$try" && break
    patience "${step// /-}-$try"
    sleep 2
  done
  sleep 3
done
# The character is copied in and the characters read again.
sleep 6
shot 6-folder-chosen
adb logcat -d -s DeskDancer:I | grep -E "characters folder|command" | tail -6

log "the character from the folder, on the screen"
patience kori
adb shell am start -W -n $pkg/.MainActivity --es command start --es character my-kori --ez calm true
sleep 10
shot 7-kori
adb shell dumpsys window windows > "$out/7-kori-windows.txt"
adb shell am start -W -n $pkg/.MainActivity --es command stop
sleep 3

log "opening the folder in the Files app"
patience files
adb shell am start -W -n $pkg/.MainActivity --es command open-folder
sleep 5
shot 8-files
adb shell dumpsys activity activities > "$out/8-activities.txt"
grep -m3 -E "ResumedActivity" "$out/8-activities.txt" || true

log "switching a move off in the settings"
patience moves
adb shell am start -W -n $pkg/.MainActivity --es command show-moves --es move backflip
sleep 3
patience moves-open
shot 9-moves
for try in 1 2 3; do
  tap_text "Backflip" "backflip-$try" && break
  patience "backflip-$try"
  sleep 2
done
sleep 2
shot 9-moves-after
adb shell input keyevent KEYCODE_HOME
sleep 2

adb logcat -d > "$out/logcat.txt"
if grep -q -F "ANR in " "$out/logcat.txt"; then
  log "what Android found not responding during the test"
  grep -E "ANR in |ActivityManager: Reason: " "$out/logcat.txt" | sed -E 's/^.*ActivityManager: //' | cut -c1-300 | tail -12
fi
log "app log"
grep -E " DeskDancer| DOTNET|AndroidRuntime|FATAL|monodroid" "$out/logcat.txt" | tail -60

python3 "$(dirname "$0")/check.py" "$out"
