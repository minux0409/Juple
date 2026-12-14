/**
 * The redirect URI of Juple's own sign-in. It renders nothing itself: the signed-in app (AppRoot, around every page of this group)
 * reads the returned code once, exchanges it, and goes on to the page that asked for the sign-in.
 */
export default function JupleSignInCallbackPage() {
  return null;
}
