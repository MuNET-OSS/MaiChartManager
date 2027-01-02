import org.gradle.api.tasks.PathSensitivity

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

val rustNdkVersion = "29.0.14206865"
val assetBundleViewerDir = rootProject.projectDir.parentFile
val rustJniLibs = layout.buildDirectory.dir("rustJniLibs")

android {
    namespace = "net.mumur.assetbundleviewer"
    compileSdk = 35
    ndkVersion = rustNdkVersion

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_21
        targetCompatibility = JavaVersion.VERSION_21
    }

    defaultConfig {
        applicationId = "net.mumur.assetbundleviewer"
        minSdk = 24
        targetSdk = 35
        versionCode = 1
        versionName = "0.1.0"
    }

    // Rust 产物直接作为 jniLibs 打包，不走 externalNativeBuild
    sourceSets["main"].jniLibs.srcDir(rustJniLibs)

    buildFeatures {
        buildConfig = true
    }

    val releaseKeystorePath = System.getenv("ANDROID_KEYSTORE_PATH")?.takeIf { it.isNotBlank() }
    signingConfigs {
        if (releaseKeystorePath != null) {
            create("release") {
                storeFile = file(releaseKeystorePath)
                storePassword = System.getenv("ANDROID_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("ANDROID_KEY_ALIAS")
                keyPassword = System.getenv("ANDROID_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        getByName("release") {
            isMinifyEnabled = false
            // 未配置发布签名凭据时回退到 debug 签名，方便本地与 CI 直接产出自用可安装 APK
            signingConfig = signingConfigs.findByName("release") ?: signingConfigs.getByName("debug")
        }
    }
}

kotlin {
    jvmToolchain(21)
}

val cargoNdkBuild = tasks.register<Exec>("cargoNdkBuild") {
    group = "build"
    description = "用 cargo-ndk 编译 ab-viewer 动态库，输出到 jniLibs"

    val androidHome = android.sdkDirectory.absolutePath
    val ndkHome = android.ndkDirectory.absolutePath
    val outputDir = rustJniLibs.get().asFile
    val release = gradle.startParameter.taskNames.any {
        it.contains("release", ignoreCase = true)
    }

    workingDir = assetBundleViewerDir
    environment("ANDROID_HOME", androidHome)
    environment("ANDROID_NDK_HOME", ndkHome)
    commandLine(
        buildList {
            add("cargo")
            add("ndk")
            listOf("arm64-v8a", "x86_64").forEach { abi ->
                add("-t")
                add(abi)
            }
            add("-o")
            add(outputDir.absolutePath)
            add("build")
            add("-p")
            add("ab-viewer")
            add("--lib")
            if (release) {
                add("--release")
            }
            if (System.getenv("CI") == "true") {
                add("--locked")
            }
        },
    )

    inputs.file(File(assetBundleViewerDir, "Cargo.toml"))
    inputs.file(File(assetBundleViewerDir, "Cargo.lock"))
    inputs.dir(File(assetBundleViewerDir, "crates/ab-core")).withPathSensitivity(PathSensitivity.RELATIVE)
    inputs.dir(File(assetBundleViewerDir, "crates/ab-viewer")).withPathSensitivity(PathSensitivity.RELATIVE)
    inputs.dir(File(assetBundleViewerDir, "assets")).withPathSensitivity(PathSensitivity.RELATIVE)
    outputs.dir(outputDir)
}

tasks.named("preBuild") {
    dependsOn(cargoNdkBuild)
}

dependencies {
    implementation("androidx.activity:activity-ktx:1.10.0")
    implementation("androidx.core:core-ktx:1.15.0")
}
