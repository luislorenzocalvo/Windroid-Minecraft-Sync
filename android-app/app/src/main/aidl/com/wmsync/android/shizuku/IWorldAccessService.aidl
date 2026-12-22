package com.wmsync.android.shizuku;

interface IWorldAccessService {
    void destroy();
    boolean isMinecraftRunning();
    String listWorldsJson();
    String listWorldFoldersJson();
    String copyWorldToStaging(String folderName, String stagingDir);
}
