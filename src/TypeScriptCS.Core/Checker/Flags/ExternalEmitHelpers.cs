// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; ExternalEmitHelpers member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum ExternalEmitHelpers : uint
{
    Rest                                     = 1u << 0,  // __rest (used by ESNext object rest transformation)
    Decorate                                 = 1u << 1,  // __decorate (used by TypeScript decorators transformation)
    Metadata                                 = 1u << 2,  // __metadata (used by TypeScript decorators transformation)
    Param                                    = 1u << 3,  // __param (used by TypeScript decorators transformation)
    Awaiter                                  = 1u << 4,  // __awaiter (used by ES2017 async functions transformation)
    Await                                    = 1u << 5,  // __await (used by ES2017 async generator transformation)
    AsyncGenerator                           = 1u << 6,  // __asyncGenerator (used by ES2017 async generator transformation)
    AsyncDelegator                           = 1u << 7,  // __asyncDelegator (used by ES2017 async generator yield* transformation)
    AsyncValues                              = 1u << 8,  // __asyncValues (used by ES2017 for..await..of transformation)
    ExportStar                               = 1u << 9,  // __exportStar (used by CommonJS/AMD/UMD module transformation)
    ImportStar                               = 1u << 10,  // __importStar (used by CommonJS/AMD/UMD module transformation)
    ImportDefault                            = 1u << 11,  // __importDefault (used by CommonJS/AMD/UMD module transformation)
    MakeTemplateObject                       = 1u << 12,  // __makeTemplateObject (used for constructing template string array objects)
    ClassPrivateFieldGet                     = 1u << 13,  // __classPrivateFieldGet (used by the class private field transformation)
    ClassPrivateFieldSet                     = 1u << 14,  // __classPrivateFieldSet (used by the class private field transformation)
    ClassPrivateFieldIn                      = 1u << 15,  // __classPrivateFieldIn (used by the class private field transformation)
    SetFunctionName                          = 1u << 16,  // __setFunctionName (used by class fields and ECMAScript decorators)
    PropKey                                  = 1u << 17,  // __propKey (used by class fields and ECMAScript decorators)
    AddDisposableResourceAndDisposeResources = 1u << 18,  // __addDisposableResource and __disposeResources (used by ESNext transformations)
    RewriteRelativeImportExtension           = 1u << 19,  // __rewriteRelativeImportExtension (used by --rewriteRelativeImportExtensions)
    ESDecorateAndRunInitializers             = Decorate,  // __esDecorate and __runInitializers (used by ECMAScript decorators transformation)

    FirstEmitHelper                          = Rest,
    LastEmitHelper                           = RewriteRelativeImportExtension,

    // Helpers included by ES2017 for..await..of
    ForAwaitOfIncludes                       = AsyncValues,

    // Helpers included by ES2017 async generators
    AsyncGeneratorIncludes                   = Await | AsyncGenerator,

    // Helpers included by yield* in ES2017 async generators
    AsyncDelegatorIncludes                   = Await | AsyncDelegator | AsyncValues,
}
