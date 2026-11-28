'use client';

import { AdminConsent } from '../AdminConsent';
import { useAdmin } from '../AdminRoot';
import { getMsal, signOut } from '../../../lib/msalClient';

/** Manual verification before rollout is available without changing the global enforcement flag. */
export default function ConsentPage() {
  const {api,config,reportFailure}=useAdmin();
  return <AdminConsent api={api} onAccepted={()=>window.location.assign('/settings')} onFailure={reportFailure}
    onSignOut={()=>{void getMsal(config).then(instance=>signOut(instance)).catch(reportFailure);}} />;
}
