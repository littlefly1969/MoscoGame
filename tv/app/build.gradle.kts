import java.net.URI

plugins {
    id("com.android.application") version "8.7.3"
    id("org.jetbrains.kotlin.android") version "2.0.21"
}

val tvOrigin = providers.gradleProperty("moscoGameTvOrigin")
    .orElse(providers.environmentVariable("MOSCOGAME_TV_ORIGIN"))
    .orNull
    ?: error("Imposta MOSCOGAME_TV_ORIGIN o -PmoscoGameTvOrigin con l'origine HTTPS di MoscoGame.")
val origin = runCatching { URI(tvOrigin) }.getOrNull()
    ?: error("L'origine TV deve avere la forma https://host oppure https://host:porta.")
val host = origin.host
val authority = if (origin.port == -1) host else "$host:${origin.port}"
require(
    origin.scheme == "https" && host != null &&
        origin.port in -1..65535 && origin.port != 0 &&
        origin.rawAuthority == authority
) {
    "L'origine TV deve avere la forma https://host oppure https://host:porta."
}
require(origin.rawPath in listOf("", "/") && origin.rawQuery == null && origin.rawFragment == null) {
    "L'origine TV non deve contenere percorsi, parametri o frammenti."
}
val tvVersionCode = providers.gradleProperty("moscoGameTvVersionCode")
    .map { it.toInt() }
    .orElse(2)
    .get()
require(tvVersionCode in 1..2100000000) { "Codice versione TV fuori intervallo." }

android {
    namespace = "io.github.littlefly1969.moscogame.tv"
    compileSdk = 35
    buildToolsVersion = "34.0.0"

    defaultConfig {
        applicationId = "io.github.littlefly1969.moscogame.tv"
        minSdk = 26
        targetSdk = 35
        versionCode = tvVersionCode
        versionName = providers.gradleProperty("moscoGameTvVersionName").orElse("0.2.0").get()
        buildConfigField("String", "TV_ORIGIN", "\"https://${origin.rawAuthority}\"")
    }

    buildFeatures {
        buildConfig = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    compilerOptions {
        jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17)
    }
}

dependencies {
    implementation("androidx.core:core:1.15.0")
    testImplementation("junit:junit:4.13.2")
}
