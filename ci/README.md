# APK signing

`microplanner-debug.jks` is a **public debug key** (store and key password `android`,
alias `androiddebugkey`). The Android workflow signs every APK with it so builds install
without any repository secrets.

Because the key is public, anyone could build an APK that Android would accept as an
update to MicroPlanner. Only install MicroPlanner APKs from this repository.

## Switching to a private key later

1. Create a key with `keytool -genkeypair -keystore microplanner.jks -alias microplanner -keyalg RSA -keysize 4096 -validity 10000`.
2. Add it as repository secrets (base64 of the .jks, alias and passwords).
3. Change the "Sign APK" step in `.github/workflows/android.yml` to use those secrets.
4. Uninstall the debug-signed app from the phone once, then install the new build.
   Android refuses updates signed by a different key.
