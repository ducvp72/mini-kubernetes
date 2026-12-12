import { useCallback, useMemo, useState } from 'react';
import { getApiBase, getStoredSecret, setStoredSecret } from './api/config.js';
import { CreateOrderForm } from './components/CreateOrderForm.jsx';
import { OrderTrackerPanel } from './components/OrderTrackerPanel.jsx';

export function App() {
  const apiBase = useMemo(() => getApiBase(), []);
  const [activeOrderCode, setActiveOrderCode] = useState('');
  const [xSecret, setXSecret] = useState(() => getStoredSecret());
  const [showSettings, setShowSettings] = useState(false);

  const handleOrderCreated = useCallback((createdResponse) => {
    if (createdResponse?.orderCode) {
      setActiveOrderCode(createdResponse.orderCode);
    }
  }, []);

  const handleLookupOrderCode = useCallback((orderCode) => {
    setActiveOrderCode(orderCode);
  }, []);

  const handleSecretChange = useCallback((event) => {
    const nextValue = event.target.value;
    setXSecret(nextValue);
    setStoredSecret(nextValue);
  }, []);

  return (
    <div className="app-shell">
      <header className="app-header">
        <div className="header-inner">
          <div>
            <span className="eyebrow">Mini Kubernetes Lab</span>
            <h1>Customer Order Portal</h1>
          </div>
          <div className="header-meta">
            <span className="pill pill-muted">API Base: {apiBase}</span>
            <button
              type="button"
              className="btn btn-outline btn-sm"
              onClick={() => setShowSettings((prev) => !prev)}
              aria-expanded={showSettings}
            >
              {showSettings ? 'Hide API Secret' : 'API Secret (Optional)'}
            </button>
          </div>
        </div>

        {showSettings && (
          <div className="settings-bar">
            <label htmlFor="xSecretInput">
              Optional <code>X-Secret</code> Header (saved in sessionStorage for direct{' '}
              <code>/api/v1/*</code> calls):
            </label>
            <input
              id="xSecretInput"
              type="password"
              value={xSecret}
              onChange={handleSecretChange}
              placeholder="Leave blank when using /web-api proxy"
              autoComplete="off"
            />
          </div>
        )}
      </header>

      <main className="main-grid">
        <CreateOrderForm apiBase={apiBase} onOrderCreated={handleOrderCreated} />
        <OrderTrackerPanel
          apiBase={apiBase}
          activeOrderCode={activeOrderCode}
          onLookupOrderCode={handleLookupOrderCode}
        />
      </main>
    </div>
  );
}

export default App;
