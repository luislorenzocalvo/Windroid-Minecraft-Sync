package com.wmsync.android.i18n

data class FriendlyError(
    val summary: String,
    val solution: String,
    val technicalDetails: String
)

object ErrorHelper {
    fun classify(error: Throwable, loc: LocalizationService): FriendlyError {
        val raw = error.message ?: error.javaClass.simpleName
        val lower = raw.lowercase()
        return when {
            lower.contains("shizuku") -> FriendlyError(
                loc.get("ErrShizukuSummary"),
                loc.get("ErrShizukuFix"),
                raw
            )
            lower.contains("minecraft is currently running") -> FriendlyError(
                loc.get("ErrMinecraftSummary"),
                loc.get("ErrMinecraftFix"),
                raw
            )
            lower.contains("librclone.so") -> FriendlyError(
                loc.get("ErrRcloneMissingSummary"),
                loc.get("ErrRcloneMissingFix"),
                raw
            )
            lower.contains("not connected") || lower.contains("authorization failed") -> FriendlyError(
                loc.get("ErrCloudSummary"),
                loc.get("ErrCloudFix"),
                raw
            )
            lower.contains("staging directory") || lower.contains("failed to create directory") ||
                lower.contains("could not create staging") -> FriendlyError(
                loc.get("ErrStagingSummary"),
                loc.get("ErrStagingFix"),
                raw
            )
            lower.contains("sha-256") || lower.contains("size mismatch") ||
                lower.contains("ready marker") || lower.contains(".mcworld") -> FriendlyError(
                loc.get("ErrContractSummary"),
                loc.get("ErrContractFix"),
                raw
            )
            else -> FriendlyError(raw, loc.get("ErrGenericFix"), raw)
        }
    }
}
