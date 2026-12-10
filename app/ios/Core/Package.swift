// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "Core",
    platforms: [.iOS(.v17), .macOS(.v14)],
    products: [.library(name: "FloorboardCore", targets: ["FloorboardCore"])],
    targets: [
        .target(name: "FloorboardCore"),
        .testTarget(name: "FloorboardCoreTests", dependencies: ["FloorboardCore"]),
    ]
)
