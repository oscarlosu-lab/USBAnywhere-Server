// USBAnywhere Server for macOS - Objective-C Exception Guard
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

#import "MacObjCGuard.h"

BOOL MacObjCTryExecute(void (NS_NOESCAPE ^block)(void), NSError * _Nullable * _Nullable error) {
    @try {
        block();
        return YES;
    } @catch (NSException *exception) {
        if (error) {
            NSString *message = exception.reason ?: exception.name ?: @"Objective-C exception";
            *error = [NSError errorWithDomain:@"MacObjCGuard.Exception"
                                         code:-5
                                     userInfo:@{NSLocalizedDescriptionKey: message}];
        }
        return NO;
    }
}
