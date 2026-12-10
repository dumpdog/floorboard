// swift-tools-version: 6.0
import PackageDescription

// iOS decides by the SDK version recorded in the binary how an app may behave: from 27.1 it gets the whole display of an iPhone Duo and the bars at the side.
// Linking on Linux records the deployment target (17.0) instead, which would mean compatibility mode, so it is stated here. Keep it, and the DT* keys in
// Info.plist, equal to the SDK that `swift sdk` has installed; build.sh checks the result.
let deployment = "17.0", sdk = "27.1"

// xtool needs exactly one library product: the app. The logic without UIKit is in Core, so its tests run on Linux.
let package = Package(
    name: "Floorboard",
    platforms: [.iOS(deployment)],
    products: [.library(name: "Floorboard", targets: ["Floorboard"])],
    dependencies: [.package(path: "Core")],
    targets: [
        .target(
            name: "Floorboard",
            dependencies: [.product(name: "FloorboardCore", package: "Core")],
            linkerSettings: [.unsafeFlags(["-Xlinker", "-platform_version", "-Xlinker", "ios", "-Xlinker", deployment, "-Xlinker", sdk])]
        ),
    ]
)
