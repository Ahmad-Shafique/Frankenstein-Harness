const { withAppBuildGradle } = require("expo/config-plugins");

function withFrankensteinHarnessSigning(config) {
  return withAppBuildGradle(config, (mod) => {
    let contents = mod.modResults.contents;
    const signingStart = contents.indexOf("    signingConfigs {");
    const buildTypesStart = contents.indexOf("    buildTypes {");

    if (signingStart < 0 || buildTypesStart < 0 || signingStart > buildTypesStart) {
      throw new Error("Frankenstein Harness signing overlay could not find the generated Android signing blocks.");
    }

    const signingEnd = contents.indexOf("\n    }", signingStart + "    signingConfigs {".length);
    if (signingEnd < 0 || signingEnd > buildTypesStart) {
      throw new Error("Frankenstein Harness signing overlay could not find the signingConfigs end.");
    }

    let signingBlock = contents.slice(signingStart, signingEnd);
    if (!signingBlock.includes("        release {")) {
      signingBlock += `
        release {
            storeFile file(System.getenv("FH_KEYSTORE_PATH"))
            storePassword System.getenv("FH_KEYSTORE_PASSWORD")
            keyAlias System.getenv("FH_KEY_ALIAS") ?: "frankenstein-harness"
            keyPassword System.getenv("FH_KEYSTORE_PASSWORD")
        }`;
      contents = contents.slice(0, signingStart) + signingBlock + contents.slice(signingEnd);
    }

    const currentBuildTypesStart = contents.indexOf("    buildTypes {");
    const releaseStart = contents.indexOf("        release {", currentBuildTypesStart);
    if (releaseStart < 0) {
      throw new Error("Frankenstein Harness signing overlay could not find the release build type.");
    }

    const releaseEnd = contents.indexOf("\n        }", releaseStart + "        release {".length);
    if (releaseEnd < 0) {
      throw new Error("Frankenstein Harness signing overlay could not find the release build type end.");
    }

    const releaseBlock = contents.slice(releaseStart, releaseEnd);
    const debugSigning = "signingConfig signingConfigs.debug";
    if (!releaseBlock.includes("signingConfig signingConfigs.release")) {
      if (!releaseBlock.includes(debugSigning)) {
        throw new Error("Frankenstein Harness signing overlay could not find the default release signing config.");
      }
      contents = contents.slice(0, releaseStart) +
        releaseBlock.replace(debugSigning, "signingConfig signingConfigs.release") +
        contents.slice(releaseEnd);
    }

    mod.modResults.contents = contents;
    return mod;
  });
}

module.exports = withFrankensteinHarnessSigning;
