#import <AuthenticationServices/AuthenticationServices.h>
#import <Foundation/Foundation.h>
#import <JupleSpecs/JupleSpecs.h>
#import <React/RCTUtils.h>

/// The system "Sign in with Apple" sheet (see src/share/specs/NativeAppleSignInIOS.ts). It only hands Apple's identity token and
/// authorization code to JS, which sends them to the Juple API once. Nothing is stored or logged here.
/// It also answers whether that authorization still stands (TN3194): JS then ends the local session; no data is deleted from here.
@interface JupleAppleSignInModule : NativeAppleSignInIOSSpecBase <NativeAppleSignInIOSSpec, ASAuthorizationControllerDelegate, ASAuthorizationControllerPresentationContextProviding>
@end

@implementation JupleAppleSignInModule {
  // The sheet on screen; only one at a time. Held so the controller lives until it answers.
  ASAuthorizationController *_controller;
  RCTPromiseResolveBlock _resolve;
  RCTPromiseRejectBlock _reject;
}

RCT_EXPORT_MODULE(NativeAppleSignInIOS)

- (instancetype)init
{
  if (self = [super init]) {
    [[NSNotificationCenter defaultCenter] addObserver:self
                                             selector:@selector(handleCredentialRevoked:)
                                                 name:ASAuthorizationAppleIDProviderCredentialRevokedNotification
                                               object:nil];
  }
  return self;
}

- (void)dealloc
{
  [[NSNotificationCenter defaultCenter] removeObserver:self];
}

- (void)handleCredentialRevoked:(NSNotification *)notification
{
  // Before JS listens there is nothing to tell: the state is asked for again when the app is shown.
  if (_eventEmitterCallback) {
    [self emitOnCredentialRevoked];
  }
}

- (void)getCredentialState:(NSString *)userId resolve:(RCTPromiseResolveBlock)resolve reject:(RCTPromiseRejectBlock)reject
{
  [[ASAuthorizationAppleIDProvider new]
      getCredentialStateForUserID:userId
                       completion:^(ASAuthorizationAppleIDProviderCredentialState state, NSError *error) {
                         NSString *answer = @"unknown";
                         // With an error the state says nothing: never end a session on it.
                         if (error == nil) {
                           switch (state) {
                             case ASAuthorizationAppleIDProviderCredentialAuthorized:
                               answer = @"authorized";
                               break;
                             case ASAuthorizationAppleIDProviderCredentialRevoked:
                               answer = @"revoked";
                               break;
                             case ASAuthorizationAppleIDProviderCredentialNotFound:
                               answer = @"notFound";
                               break;
                             case ASAuthorizationAppleIDProviderCredentialTransferred:
                               answer = @"transferred";
                               break;
                           }
                         }
                         resolve(answer);
                       }];
}

+ (BOOL)requiresMainQueueSetup
{
  return NO;
}

- (dispatch_queue_t)methodQueue
{
  return dispatch_get_main_queue();
}

- (void)signIn:(NSString *)nonce resolve:(RCTPromiseResolveBlock)resolve reject:(RCTPromiseRejectBlock)reject
{
  if (_controller != nil) {
    reject(@"in_progress", @"A sign-in is already on screen.", nil);
    return;
  }
  ASAuthorizationAppleIDRequest *request = [[ASAuthorizationAppleIDProvider new] createRequest];
  request.requestedScopes = @[ ASAuthorizationScopeEmail ];
  // The server's one-time value, unchanged: it must come back inside the identity token.
  request.nonce = nonce;
  _resolve = resolve;
  _reject = reject;
  _controller = [[ASAuthorizationController alloc] initWithAuthorizationRequests:@[ request ]];
  _controller.delegate = self;
  _controller.presentationContextProvider = self;
  [_controller performRequests];
}

- (ASPresentationAnchor)presentationAnchorForAuthorizationController:(ASAuthorizationController *)controller
{
  return RCTKeyWindow();
}

- (void)authorizationController:(ASAuthorizationController *)controller didCompleteWithAuthorization:(ASAuthorization *)authorization
{
  NSString *identityToken = nil;
  NSString *authorizationCode = nil;
  NSString *user = nil;
  if ([authorization.credential isKindOfClass:ASAuthorizationAppleIDCredential.class]) {
    ASAuthorizationAppleIDCredential *credential = (ASAuthorizationAppleIDCredential *)authorization.credential;
    identityToken = credential.identityToken ? [[NSString alloc] initWithData:credential.identityToken encoding:NSUTF8StringEncoding] : nil;
    authorizationCode = credential.authorizationCode ? [[NSString alloc] initWithData:credential.authorizationCode encoding:NSUTF8StringEncoding] : nil;
    user = credential.user;
  }
  if (identityToken != nil && authorizationCode != nil && user != nil) {
    if (_resolve) {
      _resolve(@{ @"identityToken" : identityToken, @"authorizationCode" : authorizationCode, @"user" : user });
    }
  } else if (_reject) {
    _reject(@"apple_sign_in_failed", @"Apple returned no credential.", nil);
  }
  [self finish];
}

- (void)authorizationController:(ASAuthorizationController *)controller didCompleteWithError:(NSError *)error
{
  if (_reject) {
    if ([error.domain isEqualToString:ASAuthorizationErrorDomain] && error.code == ASAuthorizationErrorCanceled) {
      _reject(@"user_cancelled", @"User cancelled flow", error);
    } else {
      _reject(@"apple_sign_in_failed", @"Sign in with Apple failed.", error);
    }
  }
  [self finish];
}

- (void)finish
{
  _controller = nil;
  _resolve = nil;
  _reject = nil;
}

- (std::shared_ptr<facebook::react::TurboModule>)getTurboModule:(const facebook::react::ObjCTurboModule::InitParams &)params
{
  return std::make_shared<facebook::react::NativeAppleSignInIOSSpecJSI>(params);
}

@end
