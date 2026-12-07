fn main() {
    csbindgen::Builder::default()
        .input_extern_file("src/lib.rs")
        .input_extern_file("src/cipher.rs")
        .input_extern_file("src/sm_access_token.rs")
        .input_extern_file("src/attachment.rs")
        .input_extern_file("src/provider.rs")
        .input_extern_file("src/kdf.rs")
        .input_extern_file("src/organization_invite.rs")
        .csharp_dll_name("libsdk")
        .csharp_namespace("Bit.RustSDK")
        .csharp_class_accessibility("public")
        .generate_csharp_file("../NativeMethods.g.cs")
        .unwrap();
}
