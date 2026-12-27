Download Nunito from https://fonts.google.com/specimen/Nunito
Extract the static Nunito-ExtraBold.ttf (weight 800), and put it next to Build.cmd.
Do not rename the variable font to this filename.
Build.cmd copies the optional font to BepInEx/plugins.
Check LogOutput.log for BG-DIAG-05 and Nunito messages.
No font is bundled. If loading fails the original fallback remains.

1.4.9: Removed mesh/render hooks. Apply Nunito after TMP text assignment, with a 100 ms fallback scan.
