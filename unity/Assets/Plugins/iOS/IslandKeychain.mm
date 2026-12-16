// Minimal Keychain bridge for storing the session token securely on iOS.
#import <Foundation/Foundation.h>
#import <Security/Security.h>

static NSString* const kService = @"com.islandsurvival.session";

static NSMutableDictionary* Query(const char* key) {
    return [@{ (__bridge id)kSecClass: (__bridge id)kSecClassGenericPassword,
               (__bridge id)kSecAttrService: kService,
               (__bridge id)kSecAttrAccount: [NSString stringWithUTF8String:key] } mutableCopy];
}

extern "C" {
void IS_KeychainDelete(const char* key) {
    SecItemDelete((__bridge CFDictionaryRef)Query(key));
}

void IS_KeychainSet(const char* key, const char* value) {
    IS_KeychainDelete(key);
    NSMutableDictionary* q = Query(key);
    q[(__bridge id)kSecValueData] = [[NSString stringWithUTF8String:value] dataUsingEncoding:NSUTF8StringEncoding];
    q[(__bridge id)kSecAttrAccessible] = (__bridge id)kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly;
    SecItemAdd((__bridge CFDictionaryRef)q, NULL);
}

char* IS_KeychainGet(const char* key) {
    NSMutableDictionary* q = Query(key);
    q[(__bridge id)kSecReturnData] = @YES;
    q[(__bridge id)kSecMatchLimit] = (__bridge id)kSecMatchLimitOne;
    CFTypeRef result = NULL;
    if (SecItemCopyMatching((__bridge CFDictionaryRef)q, &result) != errSecSuccess || result == NULL) return NULL;
    NSData* data = (__bridge_transfer NSData*)result;
    NSString* s = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    const char* utf8 = [s UTF8String];
    char* copy = (char*)malloc(strlen(utf8) + 1);
    strcpy(copy, utf8);
    return copy;
}

void IS_Free(void* p) { free(p); }
}
