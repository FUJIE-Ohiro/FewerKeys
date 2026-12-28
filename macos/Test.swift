import Foundation

func smoke() {
    precondition(String(cString:transcribe_version()) == "0.6.0")
    precondition((32...4096).contains(transcribe_abi_struct_size(2)))
    precondition(!Writer.prompt.isEmpty)
    precondition(Model.voice.source.scheme == "https" && Model.writer.source.scheme == "https")
    print("Bundle and speech ABI OK")
}

func synthetic(_ file: String) async throws {
    setbuf(stdout, nil)
    for m in Model.allCases {
        if !m.installed { try await m.install { _ in } }
        try m.verify(m.path)
        print("Verified",m.file)
    }
    let recognizer = Recognizer()
    let raw = try await recognizer.recognize(decode(URL(fileURLWithPath:file)))
    print("Synthetic transcript:",raw)
    guard raw.lowercased().contains("apple") else { throw Failure.audio }
    let writer = Writer()
    let edited = try await writer.edit(raw)
    await writer.stop()
    print("Synthetic edit:",edited)
    guard edited.lowercased().contains("apple") else { throw Failure.edit }
}
