/**
 * Which customer sign-in this build uses. Decided at bundle time, like the environment (see babel.config.js):
 * JUPLE_SIGN_IN=juple switches the app to Juple's own Google / Apple sign-in; anything else (the default) keeps Microsoft Entra
 * External ID exactly as before. Turn it on only for builds that talk to an API with Authentication:Juple:Enabled.
 */
declare const process: {
  readonly env: {
    readonly JUPLE_SIGN_IN?: string;
  };
};

export function isJupleSignIn(): boolean {
  return process.env.JUPLE_SIGN_IN === 'juple';
}
