import Foundation
@main enum App {
    static func main() async throws {
        if CommandLine.arguments.contains("--self-test") { smoke(); return }
        if CommandLine.arguments.contains("--synthetic") { try await synthetic(CommandLine.arguments.last!); return }
    }
}
