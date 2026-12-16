# Add project specific ProGuard rules here.
# You can control the set of applied configuration files using the
# proguardFiles setting in build.gradle.
#
# For more details, see
#   http://developer.android.com/guide/developing/tools/proguard.html

# If your project uses WebView with JS, uncomment the following
# and specify the fully qualified class name to the JavaScript interface
# class:
#-keepclassmembers class fqcn.of.javascript.interface.for.webview {
#   public *;
#}

# Uncomment this to preserve the line number information for
# debugging stack traces.
#-keepattributes SourceFile,LineNumberTable

# If you keep the line number information, uncomment this to
# hide the original source file name.
#-renamesourcefileattribute SourceFile

# WorkManager, which @capgo/capacitor-updater depends on, creates its Room database by reflection on the generated
# _Impl class. Room's own rule keeps the class but not its no-arg constructor under R8 full mode.
-keep class * extends androidx.room.RoomDatabase { <init>(); }

# The updater plugin calls WebViewCompat.addDocumentStartJavaScript, which returns a ScriptHandler. The plugin's own
# keep rule declares it void and so matches nothing, and R8 renames the method.
-keep class androidx.webkit.WebViewCompat { public static *** addDocumentStartJavaScript(android.webkit.WebView, java.lang.String, java.util.Set); }
