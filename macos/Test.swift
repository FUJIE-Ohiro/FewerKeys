import Foundation

func smoke() {
    precondition(String(cString:transcribe_version()) == "0.6.0")
    precondition((32...4096).contains(transcribe_abi_struct_size(2)))
    precondition(!Writer.prompt.isEmpty)
    precondition(Model.voice.source.scheme == "https" && Model.writer.source.scheme == "https")
    precondition(Writer.instructions("明天上午一起出发。").0 == Writer.prompt)
    precondition(Writer.instructions("明日の朝に出発します。").0.contains("日本語"))
    precondition(Writer.instructions("This is an apple.").0.contains("Do not translate"))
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
    let chinese = try await writer.edit("今天下午三点开会。")
    guard chinese.contains("开会") else { throw Failure.edit }
    print("Chinese editing OK")
    await writer.stop()
    print("Synthetic edit:",edited)
    guard edited.lowercased().contains("apple") else { throw Failure.edit }
}
