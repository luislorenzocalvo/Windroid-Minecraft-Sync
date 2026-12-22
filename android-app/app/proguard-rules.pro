# Keep Shizuku UserService and AIDL interfaces for remote classloader instantiation
-keep class com.wmsync.android.shizuku.ShizukuWorldService {
    <init>(android.app.Application);
    <init>();
}
-keep class com.wmsync.android.shizuku.IWorldAccessService* { *; }
