# Add project specific ProGuard rules here.
# By default, the flags in this file are appended to flags specified
# in /usr/local/Cellar/android-sdk/24.3.3/tools/proguard/proguard-android.txt
# You can edit the include path and order by changing the proguardFiles
# directive in build.gradle.
#
# For more details, see
#   http://developer.android.com/guide/developing/tools/proguard.html

# Add any project specific keep options here:

# react-native-screens: MainActivity installs RNScreensFragmentFactory, which swaps a restored screen
# Fragment for a self-removing one only when the saved class name starts with "com.swmansion.rnscreens".
# R8 renamed those classes (e.g. ScreenStackFragment -> kg2), so the check missed and the restore threw
# "Screen fragments should never be restored" on process-death / config-change recreation. Keep only the names.
-keepnames class com.swmansion.rnscreens.** extends androidx.fragment.app.Fragment
