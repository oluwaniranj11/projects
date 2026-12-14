(function () {
  const state = {
    cart: window.__INITIAL_CART__ || { items: [], totalItems: 0, subtotal: 0, discountAmount: 0, freeShippingThreshold: 250 }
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
    setTimeout(() => el.remove(), 3400);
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

    const promoBadge = document.getElementById('drawerPromoBadge');
    const promoText = document.getElementById('drawerPromoText');
    const discRow = document.getElementById('drawerDiscountRow');
    const discAmt = document.getElementById('drawerDiscountAmt');
    const promoInput = document.getElementById('drawerPromoInput');

    if (cart.appliedPromoCode) {
      if (promoBadge) promoBadge.style.display = 'flex';
      if (promoText) promoText.textContent = `${cart.appliedPromoCode} applied`;
      if (promoInput && !promoInput.value) promoInput.value = cart.appliedPromoCode;
    } else {
      if (promoBadge) promoBadge.style.display = 'none';
    }

    if (cart.discountAmount > 0) {
      if (discRow) discRow.style.display = 'flex';
      if (discAmt) discAmt.textContent = '-' + fmt(cart.discountAmount);
    } else if (discRow) {
      discRow.style.display = 'none';
    }

    const meter = document.getElementById('shippingMeter');
    if (meter) {
      const threshold = cart.freeShippingThreshold || 250;
      const pct = Math.min(100, Math.round((cart.subtotal / threshold) * 100));
      const rem = Math.max(0, threshold - cart.subtotal);
      meter.innerHTML = (cart.shippingCost === 0 && cart.totalItems > 0)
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
      body: JSON.stringify(payload || {})
    });
    return { status: res.status, data: await res.json().catch(() => ({})) };
  }

  window.AtelierCart = {
    async add(productId, size, quantity = 1) {
      const { data } = await apiPost('/api/cart/add', { productId, size, quantity });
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
      const explicitSize = quickBtn.dataset.size || '';
      const card = quickBtn.closest('.product-card');
      const select = card?.querySelector('.quick-size-select');
      const size = explicitSize || (select ? select.value : '');
      await window.AtelierCart.add(productId, size, 1);
      return;
    }

    const wishBtn = e.target.closest('[data-wishlist-toggle]');
    if (wishBtn) {
      e.preventDefault();
      const productId = parseInt(wishBtn.dataset.wishlistToggle, 10);
      const { status, data } = await apiPost('/api/wishlist/toggle', { productId });
      if (status === 401) {
        window.location.href = '/Account/Login?ReturnUrl=' + encodeURIComponent(window.location.pathname);
        return;
      }
      if (data.ok) {
        wishBtn.classList.toggle('wishlisted', data.saved);
        if (wishBtn.textContent.includes('Wishlist') || wishBtn.textContent.includes('Save')) {
          wishBtn.textContent = data.saved ? 'Saved in Wishlist' : 'Save Piece';
        }
        showToast(data.saved ? 'Saved to your Wishlist.' : 'Removed from Wishlist.');
      }
      return;
    }

    const qtyBtn = e.target.closest('[data-qty-id]');
    if (qtyBtn) {
      const id = parseInt(qtyBtn.dataset.qtyId, 10);
      const qty = parseInt(qtyBtn.dataset.qtyVal, 10);
      const { data } = await apiPost('/api/cart/update', { cartItemId: id, quantity: qty });
      if (data.cart) renderCart(data.cart);
      return;
    }

    const remBtn = e.target.closest('[data-remove-id]');
    if (remBtn) {
      const id = parseInt(remBtn.dataset.removeId, 10);
      const { data } = await apiPost('/api/cart/remove', { cartItemId: id });
      if (data.cart) renderCart(data.cart);
      return;
    }

    const chipBtn = e.target.closest('[data-ai-chip]');
    if (chipBtn) {
      sendAiMessage(chipBtn.dataset.aiChip);
      return;
    }

    if (accountDropdown && !e.target.closest('.account-menu')) {
      accountDropdown.classList.remove('open');
    }
  });

  document.getElementById('drawerPromoApplyBtn')?.addEventListener('click', async () => {
    const code = document.getElementById('drawerPromoInput')?.value || '';
    const { data } = await apiPost('/api/cart/promo', { code });
    if (data.cart) renderCart(data.cart);
    showToast(data.message || 'Promo updated.');
  });

  document.getElementById('drawerPromoRemoveBtn')?.addEventListener('click', async () => {
    const { data } = await apiPost('/api/cart/promo/remove', {});
    if (data.cart) renderCart(data.cart);
    const inp = document.getElementById('drawerPromoInput');
    if (inp) inp.value = '';
    showToast('Promo code removed.');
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

  // Atelier AI Concierge (Multi-Turn + File Upload + Live Automations)
  const aiPanel = document.getElementById('aiPanel');
  const aiMessages = document.getElementById('aiMessages');
  const aiInput = document.getElementById('aiInput');
  const aiForm = document.getElementById('aiForm');
  const aiFileInput = document.getElementById('aiFileInput');
  const aiAttachPreview = document.getElementById('aiAttachPreview');
  const aiAttachName = document.getElementById('aiAttachName');
  const aiHistory = [];

  document.getElementById('aiLauncherBtn')?.addEventListener('click', () => {
    aiPanel?.classList.toggle('open');
    if (aiPanel?.classList.contains('open')) setTimeout(() => aiInput?.focus(), 80);
  });
  document.getElementById('aiCloseBtn')?.addEventListener('click', () => {
    aiPanel?.classList.remove('open');
  });

  document.getElementById('aiAttachBtn')?.addEventListener('click', () => aiFileInput?.click());
  aiFileInput?.addEventListener('change', () => {
    const f = aiFileInput.files?.[0];
    if (f && aiAttachPreview && aiAttachName) {
      aiAttachName.textContent = `Attached: ${f.name}`;
      aiAttachPreview.style.display = 'flex';
    }
  });
  document.getElementById('aiAttachClear')?.addEventListener('click', () => {
    if (aiFileInput) aiFileInput.value = '';
    if (aiAttachPreview) aiAttachPreview.style.display = 'none';
  });

  async function sendAiMessage(text) {
    const trimmed = (text || '').trim();
    const attachedFile = aiFileInput?.files?.[0] || null;
    if ((!trimmed && !attachedFile) || !aiMessages) return;

    const userBubble = document.createElement('div');
    userBubble.className = 'ai-msg user';
    userBubble.textContent = attachedFile ? `${trimmed ? trimmed + ' ' : ''}[Attached: ${attachedFile.name}]` : trimmed;
    aiMessages.appendChild(userBubble);
    aiMessages.scrollTop = aiMessages.scrollHeight;

    const isAdminPage = window.location.pathname.toLowerCase().startsWith('/admin') || window.location.pathname.toLowerCase().startsWith('/vendor');
    let data = {};

    if (attachedFile) {
      const fd = new FormData();
      fd.append('message', trimmed);
      fd.append('adminMode', String(isAdminPage));
      fd.append('historyJson', JSON.stringify(aiHistory.slice(-8)));
      fd.append('file', attachedFile);
      const res = await fetch('/api/assistant/upload-and-chat', { method: 'POST', body: fd });
      data = await res.json().catch(() => ({}));
      if (aiFileInput) aiFileInput.value = '';
      if (aiAttachPreview) aiAttachPreview.style.display = 'none';
    } else {
      const res = await apiPost('/api/assistant/chat', {
        message: trimmed,
        adminMode: isAdminPage,
        history: aiHistory.slice(-8)
      });
      data = res.data;
    }

    const replyText = data.answer || 'Unable to respond right now.';
    aiHistory.push({ role: 'user', text: trimmed || '[Uploaded file]' });
    aiHistory.push({ role: 'assistant', text: replyText });

    if (data.updatedCart) {
      renderCart(data.updatedCart);
      showToast('Bag updated by Atelier AI.');
    }

    const botBubble = document.createElement('div');
    botBubble.className = 'ai-msg bot';
    const p = document.createElement('p');
    p.textContent = replyText;
    botBubble.appendChild(p);

    if (data.providerUsed) {
      const tag = document.createElement('div');
      tag.style.cssText = 'font-size:10px;color:var(--ink-muted);margin-top:6px;text-transform:uppercase;letter-spacing:0.06em;';
      tag.textContent = data.actionExecuted ? `${data.providerUsed} · ${data.actionExecuted}` : data.providerUsed;
      botBubble.appendChild(tag);
    }

    if (data.products && data.products.length > 0) {
      data.products.forEach(prod => {
        const card = document.createElement('div');
        card.className = 'ai-product-mini';
        card.innerHTML = `
          <img src="${prod.imageUrl}" alt="${prod.name}" />
          <div style="flex:1;min-width:0;">
            <a href="/Product/${prod.slug}" style="font-weight:600;font-size:12.5px;display:block;">${prod.name}</a>
            <small style="color:var(--ink-muted);">${fmt(prod.price)} &middot; ${prod.defaultSize}</small>
          </div>
          <button type="button" class="btn btn-primary btn-sm" data-quick-add="${prod.id}" data-size="${prod.defaultSize}">Add</button>
        `;
        botBubble.appendChild(card);
      });
    }

    aiMessages.appendChild(botBubble);
    aiMessages.scrollTop = aiMessages.scrollHeight;
  }

  aiForm?.addEventListener('submit', async (e) => {
    e.preventDefault();
    const val = aiInput?.value || '';
    if (aiInput) aiInput.value = '';
    await sendAiMessage(val);
  });

  renderCart(state.cart);
})();
