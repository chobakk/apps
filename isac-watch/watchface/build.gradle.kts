plugins {
    id("com.android.application")
}

android {
    namespace = "com.chobakk.isac.watchface"
    compileSdk = 35

    defaultConfig {
        // Watch Face Format requires the face package to be <app id>.watchfacepush or any id; keep it separate
        applicationId = "com.chobakk.isac.watchface"
        minSdk = 33
        targetSdk = 35
        versionCode = 1
        versionName = "0.1.0"
    }

    signingConfigs {
        getByName("debug") {
            storeFile = rootProject.file("isac-debug.keystore")
            storePassword = "isacdebug"
            keyAlias = "isac"
            keyPassword = "isacdebug"
        }
    }

    buildTypes {
        debug { signingConfig = signingConfigs.getByName("debug") }
    }
}
