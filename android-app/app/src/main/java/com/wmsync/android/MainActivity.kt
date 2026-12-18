package com.wmsync.android

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.wmsync.android.shizuku.ShizukuStatus
import com.wmsync.android.shizuku.StubShizukuWorldAccess

private val BgDark = Color(0xFF121418)
private val CardDark = Color(0xFF1C2026)
private val BorderDark = Color(0xFF2D333D)
private val AccentBlue = Color(0xFF3B82F6)
private val AccentGreen = Color(0xFF10B981)
private val TextPrimary = Color(0xFFF3F4F6)
private val TextMuted = Color(0xFF9CA3AF)

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            MaterialTheme(
                colorScheme = darkColorScheme(
                    background = BgDark,
                    surface = CardDark,
                    primary = AccentBlue,
                    secondary = AccentGreen,
                    onBackground = TextPrimary,
                    onSurface = TextPrimary
                )
            ) {
                WMSyncAndroidScreen()
            }
        }
    }
}

@Composable
fun WMSyncAndroidScreen() {
    val shizukuAccess = remember { StubShizukuWorldAccess() }
    val shizukuStatus = remember { shizukuAccess.getStatus() }
    var logText by remember {
        mutableStateOf("[WMSync] Android v1 scaffold ready. Shizuku status: $shizukuStatus")
    }

    Surface(modifier = Modifier.fillMaxSize(), color = BgDark) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Column {
                    Text(
                        text = "Windroid Minecraft Sync",
                        fontSize = 20.sp,
                        fontWeight = FontWeight.Bold,
                        color = TextPrimary
                    )
                    Text(
                        text = "Android Client (v1 Alpha)",
                        fontSize = 13.sp,
                        color = TextMuted
                    )
                }
            }

            SectionCard(title = "1. Shizuku Access") {
                Text(
                    text = "Status: $shizukuStatus (Wireless Debugging required for Android/data)",
                    color = TextMuted,
                    fontSize = 13.sp
                )
                Spacer(modifier = Modifier.height(8.dp))
                OutlinedButton(
                    onClick = {
                        logText += "\n[Shizuku] Guided Wireless Debugging setup will launch here."
                    },
                    border = BorderStroke(1.dp, BorderDark)
                ) {
                    Text("Setup / Check Shizuku", color = TextPrimary)
                }
            }

            SectionCard(title = "2. Cloud Provider") {
                Text(
                    text = "Provider: Not connected (OneDrive / extensible)",
                    color = TextMuted,
                    fontSize = 13.sp
                )
                Spacer(modifier = Modifier.height(8.dp))
                Button(
                    onClick = {
                        logText += "\n[Cloud] Connect flow not wired yet."
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = AccentBlue)
                ) {
                    Text("Connect Cloud Account")
                }
            }

            SectionCard(title = "3. Minecraft World") {
                Text(
                    text = "Selected world: Auto-detect via Shizuku",
                    color = TextMuted,
                    fontSize = 13.sp
                )
                Spacer(modifier = Modifier.height(8.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(
                        onClick = {
                            logText += "\n[Export] Export & verify flow queued."
                        },
                        modifier = Modifier.weight(1f),
                        colors = ButtonDefaults.buttonColors(containerColor = AccentGreen)
                    ) {
                        Text("Export World")
                    }
                    OutlinedButton(
                        onClick = {
                            logText += "\n[Import] Download & track .mcworld flow queued."
                        },
                        modifier = Modifier.weight(1f),
                        border = BorderStroke(1.dp, BorderDark)
                    ) {
                        Text("Import World", color = TextPrimary)
                    }
                }
            }

            SectionCard(title = "Activity Log") {
                Text(
                    text = logText,
                    fontFamily = FontFamily.Monospace,
                    fontSize = 12.sp,
                    color = TextMuted
                )
            }
        }
    }
}

@Composable
private fun SectionCard(title: String, content: @Composable () -> Unit) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(12.dp),
        colors = CardDefaults.cardColors(containerColor = CardDark),
        border = BorderStroke(1.dp, BorderDark)
    ) {
        Column(modifier = Modifier.padding(14.dp)) {
            Text(
                text = title,
                fontSize = 14.sp,
                fontWeight = FontWeight.SemiBold,
                color = TextPrimary
            )
            Spacer(modifier = Modifier.height(6.dp))
            content()
        }
    }
}
