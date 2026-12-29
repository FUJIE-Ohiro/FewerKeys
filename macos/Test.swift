import Foundation

func smoke() {
    testInputSafety()
    testMicrophone()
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
        try await m.checkInstalledFile()
        print("Verified",m.file)
    }
    let recognizer = Recognizer()
    for invalid in [[Float](repeating:0,count:16000), [Float](repeating:0.2,count:160)] {
        do {
            _ = try await recognizer.recognize(invalid)
            preconditionFailure("Silent or short clip was accepted")
        } catch Failure.audio {}
    }
    print("Silent and too-short audio rejected")
    let clip = try decode(URL(fileURLWithPath:file))
    let raw = try await recognizer.recognize(clip)
    print("Synthetic transcript:",raw)
    guard raw.lowercased().contains("apple") else { throw Failure.audio }
    let next = try await recognizer.recognize(clip)
    guard next.lowercased().contains("apple") && next.count < 2 * raw.count else { throw Failure.audio }
    print("Consecutive dictation OK")
    let writer = Writer()
    do {
        _ = try await writer.edit(String(repeating:"a",count:1201))
        preconditionFailure("Long text must be kept for review")
    } catch Failure.tooLong {}
    let edited = try await writer.edit(raw)
    let chinese = try await writer.edit("今天下午三点开会。")
    guard chinese.contains("开会") else { throw Failure.edit }
    print("Chinese editing OK")
    let japanese = try await writer.edit("明日の午後に東京で会いましょう。")
    guard japanese.contains("東京") else { throw Failure.edit }
    print("Japanese editing OK")
    await writer.stop()
    print("Synthetic edit:",edited)
    guard edited.lowercased().contains("apple") else { throw Failure.edit }
}
