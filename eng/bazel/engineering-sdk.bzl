"""Opt-in compiler SDK; target packs remain owned by the published dotnet extension.

Archives and SHA-512 values are from Microsoft's version-specific public and
public-checksums containers. The SDK's bundled metadata and executed compiler
versions are recorded in docs/decisions/bazel-build.md. This is deliberately not
release metadata: engineering SDKs do not have a published release date.
"""

load("@rules_dotnet//dotnet:repositories.bzl", "dotnet_sdk_repositories", "dotnet_toolchains_repo")
load("@rules_dotnet//dotnet/private/sdk:releases.bzl", "hex_to_base64")

_SDK_VERSION = "12.0.100-alpha.1.26571.102"
_RUNTIME_VERSION = "12.0.0-alpha.1.26571.102"

# The platform keys are the pinned rules' execution platforms, not target RIDs.
_ARCHIVES = {
    "x86_64-pc-windows-msvc": (
        "win-x64.zip",
        "0D97640809B705E788250A48201521BFE38C5D3C3F6CF183DCAC755839D4615084CD1AFEE5B0950372D47CA6129E62E119208B42F8F3A8D3869B7A3EF50A1AC5",
    ),
    "arm64-pc-windows-msvc": (
        "win-arm64.zip",
        "98BA27490838A3C96C91B84AD54DE197E239F4956EAB58A9229C6277422E04C6AB84F82B7AE37DDF3E445D0D5DDB05F51BC5BF5754E9885FAB16361C8A7B87CC",
    ),
    "x86_64-unknown-linux-gnu": (
        "linux-x64.tar.gz",
        "DEF677A9756182D003B460D160793AD6E4DFE0387E9A729D552FFFF4B183322B3939C41F695AB00FF9559CE074CE4F73312B77F7A0C5F6F26906BB82A53E885B",
    ),
    "arm64-unknown-linux-gnu": (
        "linux-arm64.tar.gz",
        "DF5741C655B1B70C89F71FDD83EEC5931B479CE734182D123562046208F467B5487D6A6363C713C8AFFE0C22E349A984EF1BDAEF4A2D3E4C29A95D08498C180F",
    ),
    "x86_64-apple-darwin": (
        "osx-x64.tar.gz",
        "D5C33C074ACE423FB2F655D4263343EAE75690BB3AB543B019763B1CBDE13B2D337259C2967FE04D9BE5437887ED25A82EDB5A54A79135DB953CC2AFEFCED706",
    ),
    "aarch64-apple-darwin": (
        "osx-arm64.tar.gz",
        "CEACCA56EB20E96434A933A82D244AB7BF878B8447E244E2F0E74E5828435C938DF9ACE347095F9972B9B07FB9ABAD64F50F790BCF23E1222D9E8788E0959296",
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
