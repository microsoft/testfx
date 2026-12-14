"""Opt-in compiler SDK; target packs remain owned by the published dotnet extension.

Archives and SHA-512 values are from Microsoft's version-specific public and
public-checksums containers. The SDK's bundled metadata and executed compiler
versions are recorded in docs/decisions/bazel-build.md. This is deliberately not
release metadata: engineering SDKs do not have a published release date.
"""

load("@rules_dotnet//dotnet:repositories.bzl", "dotnet_sdk_repositories", "dotnet_toolchains_repo")
load("@rules_dotnet//dotnet/private/sdk:releases.bzl", "hex_to_base64")

_SDK_VERSION = "12.0.100-alpha.1.26609.104"
_RUNTIME_VERSION = "12.0.0-alpha.1.26609.104"

# The platform keys are the pinned rules' execution platforms, not target RIDs.
_ARCHIVES = {
    "x86_64-pc-windows-msvc": (
        "win-x64.zip",
        "778F36DA3086D01DC0896AD64981EBB50910EBCA54A1E472CAFA5132C6CB65E63EB2B7F2D68CE123C054D2718E734FB819F205FE8ED930B52CC6EDFE40927498",
    ),
    "arm64-pc-windows-msvc": (
        "win-arm64.zip",
        "E5887DBBE18A26A39E57CA33513E61B0746743A782135F2D526DE5A512621236CD718CD9FFE775B8993CB5D45F555FFF2B01C14250206A9FE62A5A0B7DDEF937",
    ),
    "x86_64-unknown-linux-gnu": (
        "linux-x64.tar.gz",
        "5723ECEF9D495BEC10615ECF6C0797AD3C1FFA2431254352BBC2EBC549B7817746B292E63DE6420D712CE99DDE5D13ACFF133DA26BD5AD3CA9A1AD3DC5D3A995",
    ),
    "arm64-unknown-linux-gnu": (
        "linux-arm64.tar.gz",
        "D1B9303229B46A8382A61A57020EC627839AEA336F362856D942644401BAD6D4F3DB12BFD866F3932A387FD14054577B3FF63D843C5C7CB256BEBB88D9A192C2",
    ),
    "x86_64-apple-darwin": (
        "osx-x64.tar.gz",
        "0866DC0CF25847A0FB1BBD0669A6C405B70001438386DF945A3352E0ED91005F4837B9B9CD29DA8BE08E8F4ED2A41337095267088D6C79FBD99F7832ECEB1F54",
    ),
    "aarch64-apple-darwin": (
        "osx-arm64.tar.gz",
        "EE6DC6ABE96CF29F277DBF527E94D3DB8BF3D354F1A9037C27403329C8CCEDDB324CF677B9F8F1013EA64E97790C928DBF34D364DE2CFA3C76CAACCC33525847",
    ),
}

def _engineering_sdk_impl(module_ctx):
    global_json = json.decode(module_ctx.read(Label("//:global.json")))
    if global_json["sdk"]["version"] != _SDK_VERSION or global_json["tools"]["dotnet"] != _SDK_VERSION:
        fail("The engineering Bazel SDK must match both global.json pins. Re-verify archives, checksums, bundled metadata, and native consumers before updating eng/bazel/engineering-sdk.bzl.")

    sdk = struct(
        version = _SDK_VERSION,
        runtime_version = _RUNTIME_VERSION,
        tfm = "net12.0",
        csharp_version = "15.0",
        fsharp_version = "11.2",
        archives = {
            platform: {
                "url": "https://ci.dot.net/public/Sdk/{}/dotnet-sdk-{}-{}".format(_SDK_VERSION, _SDK_VERSION, archive),
                "integrity": "sha512-" + hex_to_base64(sha512),
            }
            for platform, (archive, sha512) in _ARCHIVES.items()
        },
    )
    dotnet_sdk_repositories(sdk)
    dotnet_toolchains_repo(
        name = "dotnet_engineering_toolchains",
        dotnet_version = _SDK_VERSION,
    )

    return module_ctx.extension_metadata(reproducible = True)

engineering_sdk = module_extension(implementation = _engineering_sdk_impl)
