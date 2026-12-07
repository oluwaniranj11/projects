(function () {
  const state = {
    cart: window.__INITIAL_CART__ || { items: [], totalItems: 0, subtotal: 0, freeShippingThreshold: 250 }
  };

  const fmt = (n) => '$' + Number(n || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

  const cartDrawer = document.getElementById('cartDrawer');
  const cartBackdrop = document.getElementById('cartBackdrop');
  const searchOverlay = document.getElementById('searchOverlay');
  const accountDropdown = document.getElementById('accountDropdown');

  function showToast(msg) {
    const container = document.getElementById('toastContainer');
    if (!container) return;
    const el = document.createElement('div');
    el.className = 'toast';
    el.textContent = msg;
    container.appendChild(el);
    setTimeout(() => el.remove(), 3200);
  }

  function openCart() {
    cartDrawer?.classList.add('open');
    cartBackdrop?.classList.add('open');
    cartDrawer?.setAttribute('aria-hidden', 'false');
  }

  function closeCart() {
    cartDrawer?.classList.remove('open');
    cartBackdrop?.classList.remove('open');
    cartDrawer?.setAttribute('aria-hidden', 'true');
  }

  function renderCart(cart) {
    state.cart = cart;
    const countEls = [document.getElementById('headerCartCount'), document.getElementById('drawerCartCount')];
    countEls.forEach(el => { if (el) el.textContent = cart.totalItems; });

    const subEl = document.getElementById('drawerSubtotal');
    if (subEl) subEl.textContent = fmt(cart.subtotal);

    const meter = document.getElementById('shippingMeter');
    if (meter) {
      const threshold = cart.freeShippingThreshold || 250;
      const pct = Math.min(100, Math.round((cart.subtotal / threshold) * 100));
      const rem = Math.max(0, threshold - cart.subtotal);
      meter.innerHTML = rem === 0 && cart.totalItems > 0
        ? `<span>You have unlocked <strong>complimentary express shipping</strong>.</span><div class="meter-bar"><div class="meter-fill" style="width:100%"></div></div>`
        : `<span>Add <strong>${fmt(rem)}</strong> more for complimentary express shipping.</span><div class="meter-bar"><div class="meter-fill" style="width:${pct}%"></div></div>`;
    }

    const body = document.getElementById('cartDrawerBody');
    const footer = document.getElementById('cartDrawerFooter');
    if (!body) return;

    if (!cart.items || cart.items.length === 0) {
      body.innerHTML = `<div style="padding:48px 0;text-align:center;color:var(--ink-muted);">
        <p style="margin-bottom:18px;">Your shopping bag is currently empty.</p>
        <a href="/Shop" class="btn btn-outline btn-sm">Explore Collection</a>
      </div>`;
      if (footer) footer.style.display = 'none';
      return;
    }

    if (footer) footer.style.display = 'block';
    body.innerHTML = cart.items.map(item => `
      <div class="cart-item-row">
        <a href="/Product/${item.productSlug}">
          <img src="${item.imageUrl}" alt="${item.productName}" />
        </a>
        <div>
          <div style="display:flex;justify-content:space-between;gap:8px;align-items:flex-start;">
            <a href="/Product/${item.productSlug}" style="font-weight:600;font-size:13.5px;line-height:1.3;">${item.productName}</a>
            <button type="button" data-remove-id="${item.id}" style="background:none;border:none;color:var(--ink-muted);cursor:pointer;font-size:16px;" aria-label="Remove item">&times;</button>
          </div>
          <div style="font-size:12px;color:var(--ink-muted);margin:4px 0 10px;">
            ${item.colorName} &middot; Size ${item.selectedSize}
          </div>
          <div style="display:flex;justify-content:space-between;align-items:center;">
            <div class="qty-stepper">
              <button type="button" data-qty-id="${item.id}" data-qty-val="${item.quantity - 1}">&minus;</button>
              <span>${item.quantity}</span>
              <button type="button" data-qty-id="${item.id}" data-qty-val="${item.quantity + 1}">+</button>
            </div>
            <strong style="font-size:13.5px;">${fmt(item.lineTotal)}</strong>
          </div>
        </div>
      </div>
    `).join('');
  }

  async function apiPost(url, payload) {
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    });
    return await res.json();
  }

  window.AtelierCart = {
    async add(productId, size, quantity = 1) {
      const data = await apiPost('/api/cart/add', { productId, size, quantity });
      if (data.cart) renderCart(data.cart);
      if (data.ok) {
        showToast(data.message || 'Added to bag.');
        openCart();
      } else {
        showToast(data.message || 'Unable to add item.');
      }
    }
  };

  document.addEventListener('click', async (e) => {
    const quickBtn = e.target.closest('[data-quick-add]');
    if (quickBtn) {
      e.preventDefault();
      const productId = parseInt(quickBtn.dataset.quickAdd, 10);
      const card = quickBtn.closest('.product-card');
      const select = card?.querySelector('.quick-size-select');
      const size = select ? select.value : '';
      await window.AtelierCart.add(productId, size, 1);
      return;
    }

    const qtyBtn = e.target.closest('[data-qty-id]');
    if (qtyBtn) {
      const id = parseInt(qtyBtn.dataset.qtyId, 10);
      const qty = parseInt(qtyBtn.dataset.qtyVal, 10);
      const data = await apiPost('/api/cart/update', { cartItemId: id, quantity: qty });
      if (data.cart) renderCart(data.cart);
      return;
    }

    const remBtn = e.target.closest('[data-remove-id]');
    if (remBtn) {
      const id = parseInt(remBtn.dataset.removeId, 10);
      const data = await apiPost('/api/cart/remove', { cartItemId: id });
      if (data.cart) renderCart(data.cart);
      return;
    }

    if (accountDropdown && !e.target.closest('.account-menu')) {
      accountDropdown.classList.remove('open');
    }
  });

  document.getElementById('openCartBtn')?.addEventListener('click', openCart);
  document.getElementById('closeCartBtn')?.addEventListener('click', closeCart);
  cartBackdrop?.addEventListener('click', closeCart);

  document.getElementById('accountMenuBtn')?.addEventListener('click', () => {
    accountDropdown?.classList.toggle('open');
  });

  document.getElementById('mobileMenuBtn')?.addEventListener('click', () => {
    document.getElementById('mainNav')?.classList.toggle('open');
  });

  // Search overlay
  const searchInput = document.getElementById('liveSearchInput');
  const searchResults = document.getElementById('liveSearchResults');
  document.getElementById('openSearchBtn')?.addEventListener('click', () => {
    searchOverlay?.classList.add('open');
    searchOverlay?.setAttribute('aria-hidden', 'false');
    setTimeout(() => searchInput?.focus(), 100);
  });
  document.getElementById('closeSearchBtn')?.addEventListener('click', () => {
    searchOverlay?.classList.remove('open');
    searchOverlay?.setAttribute('aria-hidden', 'true');
  });

  let searchTimer = null;
  searchInput?.addEventListener('input', () => {
    clearTimeout(searchTimer);
    const q = searchInput.value.trim();
    if (!q) {
      if (searchResults) searchResults.innerHTML = '';
      return;
    }
    searchTimer = setTimeout(async () => {
      const res = await fetch(`/api/products/search?q=${encodeURIComponent(q)}`);
      const items = await res.json();
      if (!searchResults) return;
      if (!items.length) {
        searchResults.innerHTML = `<p style="color:var(--ink-muted);font-size:13.5px;">No pieces found matching "${q}".</p>`;
        return;
      }
      searchResults.innerHTML = items.map(p => `
        <a href="/Product/${p.slug}" class="search-hit">
          <img src="${p.imageUrl}" alt="${p.name}" />
          <div>
            <div class="search-hit-title">${p.name}</div>
            <div class="search-hit-meta">${p.category} &middot; ${fmt(p.price)}</div>
          </div>
        </a>
      `).join('');
    }, 220);
  });

  renderCart(state.cart);
})();
